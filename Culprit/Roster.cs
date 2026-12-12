using System.Collections;
using System.Reflection;
using System.Threading;
using Culprit.Core.Attribution;
using Culprit.Probes;
using Dalamud.Plugin;

namespace Culprit;

public sealed record PluginInfo(string InternalName, string DisplayName, bool IsDev);

/// <summary>
/// The current plugin set from the public API, plus a type-name index built by reflection over
/// each loaded plugin's assembly so update-handler keys can be mapped back to a plugin. The index
/// is built on a background thread, at startup and after every plugin change, and only reflects
/// over plugins that are new or whose assembly changed (a dev plugin reload gets a new
/// ModuleVersionId). The sampler swaps a finished index in on the framework thread through
/// AdoptBuiltIndex(). Dalamud can raise ActivePluginsChanged on a thread-pool thread, so the
/// handler only sets a dirty flag that the sampler consumes on the framework thread.
/// </summary>
internal sealed class Roster : IDisposable
{
    public const string HandlerMapProbeName = "Handler map";

    private static readonly TimeSpan HandlerMapRefreshInterval = TimeSpan.FromSeconds(5);

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly DalamudInternals internals;
    private readonly Dictionary<string, PluginInfo> plugins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> byDisplayName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Guid Mvid, List<string> Names)> typeNamesByPlugin = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource cts = new();
    private readonly Members? delegateMembers;
    private Task indexBuild = Task.CompletedTask;
    private TypeIndex? builtIndex;
    private int indexBuildQueued;
    private int dirty;
    private DateTime lastHandlerMapRefresh = DateTime.MinValue;
    private bool handlerMapFailureLogged;

    public Roster(IDalamudPluginInterface pluginInterface, DalamudInternals internals)
    {
        this.pluginInterface = pluginInterface;
        this.internals = internals;
        this.Resolver = new HandlerResolver(this.HandlerMap, this.TypeIndex);
        this.RebuildPluginList();
        pluginInterface.ActivePluginsChanged += this.OnActivePluginsChanged;

        try
        {
            var frameworkType = internals.GetType("Dalamud.Game.Framework");
            var frameworkUpdateField = DalamudInternals.Field(frameworkType, "Update");
            var framework = internals.GetService("Dalamud.Game.Framework");
            var scopedType = internals.GetType("Dalamud.Game.FrameworkPluginScoped");
            var scopedPluginField = DalamudInternals.Field(scopedType, "plugin");
            var scopedUpdateField = DalamudInternals.Field(scopedType, "Update");
            var localPluginType = internals.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin");
            var internalNameProperty = DalamudInternals.Property(localPluginType, "InternalName");

            this.delegateMembers = new Members(framework, frameworkUpdateField, scopedType, scopedPluginField, scopedUpdateField, internalNameProperty);
            this.HandlerMapStatus = ProbeStatus.Ok(HandlerMapProbeName);
        }
        catch (Exception e)
        {
            this.delegateMembers = null;
            this.HandlerMapStatus = ProbeStatus.Failed(HandlerMapProbeName, e);
        }

        this.Indexing = true;
        this.QueueIndexBuild();
    }

    public IReadOnlyDictionary<string, PluginInfo> Plugins => this.plugins;

    public TypeIndex TypeIndex { get; } = new();

    public HandlerKeyMap HandlerMap { get; } = new();

    public HandlerResolver Resolver { get; }

    public ProbeStatus AttributionStatus { get; private set; } = ProbeStatus.Ok("Attribution");

    public ProbeStatus HandlerMapStatus { get; private set; } = ProbeStatus.Ok(HandlerMapProbeName);

    /// <summary>True while the initial background type index build has not yet been adopted.</summary>
    public bool Indexing { get; private set; }

    public string? DisplayName(string internalName) =>
        this.plugins.TryGetValue(internalName, out var info) ? info.DisplayName : null;

    public string? InternalNameForDisplay(string displayName) =>
        this.byDisplayName.GetValueOrDefault(displayName);

    public string? InternalNameForAssembly(Assembly assembly) =>
        this.pluginInterface.GetPlugin(assembly)?.InternalName;

    /// <summary>Returns whether the plugin set changed since the last call, clearing the flag.</summary>
    public bool ConsumeDirty() => Interlocked.Exchange(ref this.dirty, 0) == 1;

    public void Dispose()
    {
        this.pluginInterface.ActivePluginsChanged -= this.OnActivePluginsChanged;
        this.cts.Cancel();
        this.cts.Dispose();
    }

    private void OnActivePluginsChanged(IActivePluginsChangedEventArgs args) => Interlocked.Exchange(ref this.dirty, 1);

    public void Rebuild()
    {
        this.RebuildPluginList();
        this.RefreshHandlerMap();
        this.QueueIndexBuild();
    }

    public void AdoptBuiltIndex()
    {
        if (Interlocked.Exchange(ref this.builtIndex, null) is { } built)
        {
            this.TypeIndex.ReplaceWith(built);
            this.Indexing = false;
        }
    }

    private void QueueIndexBuild()
    {
        if (Interlocked.Exchange(ref this.indexBuildQueued, 1) == 1)
        {
            return;
        }

        var token = this.cts.Token;
        this.indexBuild = this.indexBuild.ContinueWith(_ => this.BuildIndex(token), token, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void BuildIndex(CancellationToken token)
    {
        Interlocked.Exchange(ref this.indexBuildQueued, 0);
        try
        {
            var loadedNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, assembly) in this.LoadedPluginAssemblies())
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                loadedNames.Add(name);
                var mvid = assembly.ManifestModule.ModuleVersionId;
                if (!this.typeNamesByPlugin.TryGetValue(name, out var cached) || cached.Mvid != mvid)
                {
                    this.typeNamesByPlugin[name] = (mvid, TypeNames(assembly));
                }
            }

            foreach (var name in this.typeNamesByPlugin.Keys.Where(n => !loadedNames.Contains(n)).ToList())
            {
                this.typeNamesByPlugin.Remove(name);
            }

            var index = new TypeIndex();
            foreach (var (name, entry) in this.typeNamesByPlugin)
            {
                foreach (var typeName in entry.Names)
                {
                    index.Add(typeName, name);
                }
            }

            this.AttributionStatus = ProbeStatus.Ok("Attribution");
            Volatile.Write(ref this.builtIndex, index);
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            Services.Log.Warning(e, "Culprit could not build the type index; update handlers will be unattributed");
            this.AttributionStatus = ProbeStatus.Failed("Attribution", e);
            this.Indexing = false;
        }
    }

    /// <summary>True once at least 5 seconds passed since the handler map was last refreshed.</summary>
    public bool ShouldRefreshHandlerMap(DateTime now) => now - this.lastHandlerMapRefresh >= HandlerMapRefreshInterval;

    /// <summary>
    /// Rebuilds HandlerMap from Dalamud's own Framework.Update subscription lists: one
    /// FrameworkPluginScoped entry per plugin, each holding that plugin's own Update delegate.
    /// This gives an exact key-to-plugin map for every handler, including static handlers and
    /// lambdas that a type-name index cannot place, in microseconds. Entries on the global
    /// delegate that are not scoped to a plugin belong to Dalamud itself. Framework thread only.
    /// </summary>
    public void RefreshHandlerMap()
    {
        this.lastHandlerMapRefresh = DateTime.UtcNow;

        if (this.delegateMembers is not { } members)
        {
            return;
        }

        try
        {
            this.HandlerMap.Clear();

            if (members.FrameworkUpdateField.GetValue(members.Framework) is not Delegate globalUpdate)
            {
                this.HandlerMapStatus = ProbeStatus.Ok(HandlerMapProbeName);
                this.handlerMapFailureLogged = false;
                return;
            }

            foreach (var entry in globalUpdate.GetInvocationList())
            {
                if (members.ScopedType.IsInstanceOfType(entry.Target))
                {
                    var plugin = members.ScopedPluginField.GetValue(entry.Target);
                    if (plugin is null || members.InternalNameProperty.GetValue(plugin) is not string internalName)
                    {
                        continue;
                    }

                    if (members.ScopedUpdateField.GetValue(entry.Target) is not Delegate scopedUpdate)
                    {
                        continue;
                    }

                    foreach (var handler in scopedUpdate.GetInvocationList())
                    {
                        this.HandlerMap.Add($"{handler.Target}::{handler.Method.Name}", internalName);
                    }
                }
                else
                {
                    this.HandlerMap.Add($"{entry.Target}::{entry.Method.Name}", HandlerResolver.DalamudInternalName);
                }
            }

            this.HandlerMapStatus = ProbeStatus.Ok(HandlerMapProbeName);
            this.handlerMapFailureLogged = false;
        }
        catch (Exception e)
        {
            // A half-built map from this attempt could resolve a key that would have become
            // ambiguous had the loop reached its other occurrence, so drop it rather than serve it.
            this.HandlerMap.Clear();
            this.HandlerMapStatus = ProbeStatus.Failed(HandlerMapProbeName, e);
            if (!this.handlerMapFailureLogged)
            {
                Services.Log.Warning(e, "Culprit could not build the handler map; some update handlers may be unattributed");
                this.handlerMapFailureLogged = true;
            }
        }
    }

    private void RebuildPluginList()
    {
        this.plugins.Clear();
        this.byDisplayName.Clear();
        foreach (var plugin in this.pluginInterface.InstalledPlugins)
        {
            if (!plugin.IsLoaded)
            {
                continue;
            }

            this.plugins[plugin.InternalName] = new PluginInfo(plugin.InternalName, plugin.Name, plugin.IsDev);
            this.byDisplayName[plugin.Name] = plugin.InternalName;
        }

        this.plugins[HandlerResolver.DalamudInternalName] = new PluginInfo(HandlerResolver.DalamudInternalName, "Dalamud (internal)", false);
        this.byDisplayName["Dalamud (internal)"] = HandlerResolver.DalamudInternalName;
    }

    /// <summary>The loaded plugins and their assemblies, read via Dalamud's internal LocalPlugin list.</summary>
    private List<(string Name, Assembly Assembly)> LoadedPluginAssemblies()
    {
        var pluginManager = this.internals.GetService("Dalamud.Plugin.Internal.PluginManager");
        var installed = (IEnumerable)(DalamudInternals.Property(pluginManager.GetType(), "InstalledPlugins").GetValue(pluginManager) ?? Array.Empty<object>());
        var localPlugin = this.internals.GetType("Dalamud.Plugin.Internal.Types.LocalPlugin");
        var isLoaded = DalamudInternals.Property(localPlugin, "IsLoaded");
        var internalName = DalamudInternals.Property(localPlugin, "InternalName");
        var assemblyProperty = DalamudInternals.Property(localPlugin, "Assembly");

        var result = new List<(string, Assembly)>();
        foreach (var plugin in installed)
        {
            if (isLoaded.GetValue(plugin) is not true
                || internalName.GetValue(plugin) is not string name
                || assemblyProperty.GetValue(plugin) is not Assembly assembly)
            {
                continue;
            }

            result.Add((name, assembly));
        }

        return result;
    }

    private static List<string> TypeNames(Assembly assembly)
    {
        var names = new List<string>();
        foreach (var type in SafeTypes(assembly))
        {
            if (type.FullName is { } fullName)
            {
                names.Add(fullName);
            }

            // Generic instantiations render differently in Dalamud's handler keys than in FullName.
            var typeString = type.ToString();
            if (typeString != type.FullName)
            {
                names.Add(typeString);
            }
        }

        return names;
    }

    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t is not null).Select(t => t!).ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Reflection members needed to walk Dalamud's Framework.Update subscription lists.</summary>
    private sealed record Members(
        object Framework,
        FieldInfo FrameworkUpdateField,
        Type ScopedType,
        FieldInfo ScopedPluginField,
        FieldInfo ScopedUpdateField,
        PropertyInfo InternalNameProperty);
}
