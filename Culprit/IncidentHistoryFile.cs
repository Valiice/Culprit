using Culprit.Core;

namespace Culprit;

internal sealed class IncidentHistoryFile : IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(10);

    private readonly IncidentStore store;
    private readonly string path = Path.Combine(Services.PluginInterface.ConfigDirectory.FullName, "incidents.json");
    private readonly CancellationTokenSource cts = new();
    private bool saveScheduled;

    public IncidentHistoryFile(IncidentStore store)
    {
        this.store = store;
        store.Changed += this.OnChanged;
        _ = this.LoadAsync();
    }

    public void Dispose()
    {
        this.store.Changed -= this.OnChanged;
        this.cts.Cancel();
        this.cts.Dispose();
        if (this.saveScheduled)
        {
            this.Save();
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            if (!Services.ReliableFileStorage.Exists(this.path))
            {
                return;
            }

            var incidents = IncidentHistory.Parse(await Services.ReliableFileStorage.ReadAllTextAsync(this.path));
            await Services.Framework.RunOnFrameworkThread(() => this.store.Restore(incidents));
            Diagnostics.Event($"HISTORY restored {incidents.Count} incidents");
        }
        catch (Exception e)
        {
            Diagnostics.Error(e, "incident history read");
        }
    }

    private void OnChanged()
    {
        if (this.saveScheduled)
        {
            return;
        }

        this.saveScheduled = true;
        Services.Framework.RunOnTick(this.Save, SaveDelay, cancellationToken: this.cts.Token);
    }

    private void Save()
    {
        this.saveScheduled = false;
        _ = this.WriteAsync(IncidentHistory.Serialize(this.store.OldestFirst()));
    }

    private async Task WriteAsync(string text)
    {
        try
        {
            await Services.ReliableFileStorage.WriteAllTextAsync(this.path, text);
        }
        catch (Exception e)
        {
            Diagnostics.Error(e, "incident history write");
        }
    }
}
