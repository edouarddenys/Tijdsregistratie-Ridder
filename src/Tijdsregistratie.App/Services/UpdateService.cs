using Tijdsregistratie.Core;
using Velopack;
using Velopack.Sources;

namespace Tijdsregistratie.App.Services;

/// <summary>
/// Haalt nieuwe versies op uit GitHub Releases (Velopack).
/// Een gedownloade update wordt automatisch geïnstalleerd bij de volgende start,
/// of meteen via "Update installeren" in het menu.
/// </summary>
public sealed class UpdateService
{
    private readonly UpdateManager? _manager;
    private UpdateInfo? _ready;
    private bool _checking;

    public event Action? StateChanged;

    public UpdateService(AppSettings settings)
    {
        var repo = string.IsNullOrWhiteSpace(settings.UpdateRepoUrl) ? Paths.BuiltInRepoUrl : settings.UpdateRepoUrl;
        if (string.IsNullOrWhiteSpace(repo))
        {
            DisabledReason = "geen GitHub-repository ingesteld";
            return;
        }
        try
        {
            var token = string.IsNullOrWhiteSpace(settings.UpdateToken) ? null : settings.UpdateToken;
            var mgr = new UpdateManager(new GithubSource(repo, token, false), null, null);
            if (!mgr.IsInstalled)
            {
                DisabledReason = "niet geïnstalleerd via de installer (ontwikkelversie)";
                return;
            }
            _manager = mgr;
        }
        catch (Exception ex)
        {
            DisabledReason = "fout bij initialiseren";
            Log.Error("UpdateManager", ex);
        }
    }

    public bool Enabled => _manager != null;
    public string? DisabledReason { get; }
    public string? ReadyVersion => _ready?.TargetFullRelease.Version.ToString();

    /// <summary>Controleert en downloadt. Geeft een tekst terug voor de gebruiker.</summary>
    public async Task<string> CheckAndDownloadAsync()
    {
        if (_manager == null) return $"Updates zijn uitgeschakeld ({DisabledReason}).";
        if (_ready != null) return $"Versie {ReadyVersion} staat klaar.";
        if (_checking) return "Bezig met controleren…";
        _checking = true;
        try
        {
            var info = await _manager.CheckForUpdatesAsync();
            if (info == null) return $"Je hebt de nieuwste versie ({Paths.Version}).";
            await _manager.DownloadUpdatesAsync(info, null, default);
            _ready = info;
            Log.Info($"Update {ReadyVersion} gedownload");
            StateChanged?.Invoke();
            return $"Versie {ReadyVersion} is gedownload.";
        }
        catch (Exception ex)
        {
            Log.Error("Update controleren mislukt", ex);
            return "Controleren op updates mislukt (geen internet of GitHub niet bereikbaar).";
        }
        finally
        {
            _checking = false;
        }
    }

    /// <summary>Installeert de klaarstaande update en herstart het programma.</summary>
    public void ApplyAndRestart()
    {
        if (_manager == null || _ready == null) return;
        Log.Info($"Update {ReadyVersion} installeren en herstarten");
        _manager.ApplyUpdatesAndRestart(_ready.TargetFullRelease, null);
    }

    /// <summary>Bij afsluiten: klaarstaande update stil installeren (zonder herstart).</summary>
    public void ApplyOnExit()
    {
        if (_manager == null || _ready == null) return;
        try
        {
            _manager.WaitExitThenApplyUpdates(_ready.TargetFullRelease, true, false, null);
        }
        catch (Exception ex)
        {
            Log.Error("Update bij afsluiten", ex);
        }
    }
}
