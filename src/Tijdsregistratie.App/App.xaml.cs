using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Tijdsregistratie.App.Services;
using Tijdsregistratie.App.Views;
using Tijdsregistratie.Core;

namespace Tijdsregistratie.App;

/// <summary>Verbindt alle onderdelen: teller, planning, vensters, slaapstand, SolidWorks en updates.</summary>
public partial class App : Application
{
    public AppSettings Settings { get; private set; } = new();
    public IDayStore Store { get; private set; } = null!;
    public TimerService Timer { get; private set; } = null!;
    public ITimesheetExporter Exporter { get; private set; } = null!;
    public UpdateService Updates { get; private set; } = null!;

    private ScheduleService _schedule = null!;
    private CachingBonSource _bonSource = null!;
    private IReadOnlyList<BonInfo> _bonCache = Array.Empty<BonInfo>();
    private DateTime _bonCacheTime = DateTime.MinValue;
    private string _bonError = "";

    private TimerWindow _window = null!;
    private TrayIcon? _tray;
    private PowerMonitor? _power;
    private SolidWorksWatcher? _solidWorks;
    private PromptWindow? _prompt;
    private DayOverviewWindow? _overview;
    private DispatcherTimer? _tick;
    private DateTime? _remindAt;
    private DateTime _solidWorksQuietUntil = DateTime.MinValue;
    private DateOnly? _solidWorksMutedOn;
    private DateTime _nextUpdateCheck;
    private readonly DateTime _startedAt = DateTime.Now;
    private EventWaitHandle? _showSignal;

    public static new App Current => (App)Application.Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error("Onverwachte fout", ex.Exception);
            MessageBox.Show("Er ging iets mis:\n\n" + ex.Exception.Message + "\n\nDetails staan in " + Paths.LogFile,
                "Tijdsregistratie", MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };
        Log.Info($"Start versie {Paths.Version}");

        try
        {
            Settings = AppSettings.LoadLayered(Paths.SharedSettings, Paths.UserSettings);
        }
        catch (Exception ex)
        {
            Log.Error("Instellingen lezen mislukt", ex);
            MessageBox.Show("De instellingen konden niet gelezen worden; standaardwaarden worden gebruikt.\n\n" + ex.Message,
                "Tijdsregistratie", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Store = new JsonDayStore(Paths.DataFolder);
        Timer = new TimerService(Store, new SystemClock());
        Timer.RecoverOpenSegments();
        _schedule = new ScheduleService(Settings, Timer.State.FiredScheduleKeys);
        _bonSource = new CachingBonSource(
            Settings.BonSource == BonSourceType.RidderDatabase
                ? new RidderDatabaseBonSource(Settings.RidderDatabase)
                : new FileBonSource(Settings.BonListPath),
            Path.Combine(Paths.DataFolder, "bonnen-cache.json"));
        Log.Info($"Bonnen uit: {Settings.BonSource}");
        Exporter = new ExcelExporter(Settings.ResolvedExportFolder);
        Updates = new UpdateService(Settings);

        _window = new TimerWindow();
        _window.Show();

        _tray = new TrayIcon(ShowMainWindow, new (string, Action)[]
        {
            ("Venster tonen", ShowMainWindow),
            ("Start / pauze", ToggleStartPause),
            ("Dagoverzicht", () => ShowOverview(DateOnly.FromDateTime(DateTime.Now))),
            ("-", () => { }),
            ("Afsluiten", RequestExit),
        });

        _power = new PowerMonitor(_window, Settings.PauseOnLock);
        _power.Away += OnAway;
        _power.Back += OnBack;

        if (Settings.SolidWorks.Enabled)
        {
            _solidWorks = new SolidWorksWatcher(Settings.SolidWorks);
            _solidWorks.DocumentActivated += mark => Dispatcher.BeginInvoke(() =>
            {
                if (Timer.IsRunning || Settings.SolidWorks.MarkWhilePaused) Timer.AddMark(mark);
            });
            _solidWorks.Activity += label => Dispatcher.BeginInvoke(() => OnSolidWorksActivity(label));
        }

        Timer.Changed += OnTimerChanged;
        Timer.GapDetected += _ => ShowPrompt("De pc was een tijd niet actief. De teller is gepauzeerd.\nTeller opnieuw starten?");
        Updates.StateChanged += () => Dispatcher.BeginInvoke(OnUpdateReady);

        AutoStart.Set(Settings.StartWithWindows);

        ListenForSecondInstance();

        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => OnTick();
        _tick.Start();

        OnTimerChanged();
        _nextUpdateCheck = DateTime.Now.AddSeconds(5);

        PreloadBons();
        Dispatcher.BeginInvoke(StartupChecks, DispatcherPriority.ApplicationIdle);
    }

    private void StartupChecks()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var unsaved = Store.ListDays()
            .Where(d => d < today && d >= today.AddDays(-31))
            .Select(Store.Load)
            .Where(d => d.HasData && d.ExportedAt == null)
            .ToList();
        if (unsaved.Count > 0)
        {
            var list = string.Join(", ", unsaved.Select(d => d.Date.ToString("ddd dd/MM")));
            if (MessageBox.Show($"De uren van {list} zijn nog niet gecontroleerd en opgeslagen.\n\nNu nakijken?",
                    "Tijdsregistratie", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                ShowOverview(unsaved[0].Date);
            }
        }

        if (!Timer.IsRunning && Settings.IsWorkDay(today))
        {
            var greeting = TimeOnly.FromDateTime(DateTime.Now) < Settings.LunchStart ? "Goeiemorgen!" : "Welkom!";
            ShowPrompt($"{greeting} Teller starten?");
            // Niet nogmaals vragen om 7:00 als het programma al eerder gestart is.
            _schedule.MarkFired(today, ScheduleEvent.MorningPrompt);
        }
    }

    private void OnTick()
    {
        var now = DateTime.Now;
        Timer.Tick();

        foreach (var ev in _schedule.Tick(now))
            HandleSchedule(ev);

        if (_remindAt is { } at && now >= at)
        {
            _remindAt = null;
            if (!Timer.IsRunning && Settings.IsWorkDay(DateOnly.FromDateTime(now))
                && TimeOnly.FromDateTime(now) < Settings.EndOfDay)
                ShowPrompt("De teller staat nog altijd stil. Starten?");
        }

        if (now >= _nextUpdateCheck)
        {
            _nextUpdateCheck = now.AddHours(3);
            _ = Updates.CheckAndDownloadAsync();
        }

        _window.Refresh();
        if (now.Second == 0) UpdateTray();
    }

    private void HandleSchedule(ScheduleEvent ev)
    {
        Log.Info("Planning: " + ev);
        switch (ev)
        {
            case ScheduleEvent.MorningPrompt:
                if (!Timer.IsRunning) ShowPrompt("Goeiemorgen! Teller starten?");
                break;
            case ScheduleEvent.LunchPause:
                if (Timer.IsRunning)
                {
                    Timer.Pause("middagpauze");
                    _tray?.ShowBalloon("Middagpauze", "De teller is gepauzeerd. Smakelijk!");
                }
                ClosePrompt();
                break;
            case ScheduleEvent.LunchPrompt:
                if (!Timer.IsRunning) ShowPrompt("De middagpauze is voorbij. Teller opnieuw starten?");
                break;
            case ScheduleEvent.EndOfDay:
                ClosePrompt();
                _remindAt = null;
                ShowOverview(DateOnly.FromDateTime(DateTime.Now), endOfDay: true);
                break;
        }
    }

    // ---------- Slaapstand / deksel / vergrendelen ----------

    private void OnAway(string reason, DateTime at)
    {
        Log.Info($"Weg: {reason}");
        if (Timer.IsRunning) Timer.Pause(reason, at);
        ClosePrompt();
    }

    private void OnBack(string reason)
    {
        Log.Info($"Terug: {reason}");
        var now = DateTime.Now;
        var t = TimeOnly.FromDateTime(now);
        if (Timer.IsRunning || !Settings.IsWorkDay(DateOnly.FromDateTime(now))) return;
        // Tijdens de middagpauze wacht de vraag tot het einde van de pauze.
        if (t >= Settings.LunchStart && t < Settings.LunchEnd) return;
        ShowPrompt("Welkom terug! Teller starten?");
    }

    // ---------- Starten / pauzeren ----------

    public void ToggleStartPause()
    {
        if (Timer.IsRunning) Timer.Pause("gepauzeerd");
        else ChooseBonAndStart();
    }

    /// <summary>Opent de bonkiezer; bij keuze start de teller op die bon.</summary>
    public void ChooseBonAndStart(Window? owner = null)
    {
        var bon = BonPickerWindow.Pick(owner ?? _window, "Op welke productiebon wil je registreren?");
        if (bon != null) StartOn(bon);
    }

    public void StartOn(BonInfo bon)
    {
        Timer.Start(bon);
        // Het SolidWorks-bestand dat al open staat ook markeren, zodat het blok later te splitsen is.
        if (_solidWorks?.CurrentMark is { } current)
        {
            Timer.AddMark(new Mark
            {
                Time = DateTime.Now,
                DrawingNumber = current.DrawingNumber,
                Description = current.Description,
                FilePath = current.FilePath,
            });
        }
        ClosePrompt();
        _remindAt = null;
    }

    public void ShowPrompt(string message, bool fromSolidWorks = false)
    {
        _remindAt = null;
        if (_prompt == null)
        {
            _prompt = new PromptWindow();
            _prompt.Closed += (_, _) => _prompt = null;
            _prompt.Snoozed += () =>
            {
                var minutes = Math.Max(5, Settings.RemindAgainMinutes);
                if (Settings.RemindAgainMinutes > 0) _remindAt = DateTime.Now.AddMinutes(Settings.RemindAgainMinutes);
                // Na "Later" ook SolidWorks een tijdje niet laten vragen.
                _solidWorksQuietUntil = DateTime.Now.AddMinutes(minutes);
            };
            _prompt.MutedToday += () =>
            {
                _solidWorksMutedOn = DateOnly.FromDateTime(DateTime.Now);
                Log.Info("SolidWorks-meldingen uit voor vandaag");
            };
        }
        _prompt.Setup(message, Timer.LastBon, showMuteToday: fromSolidWorks);
        _prompt.ShowNearCorner();
    }

    /// <summary>Er wordt in SolidWorks gewerkt: staat de teller stil, vraag dan om te starten.</summary>
    private void OnSolidWorksActivity(string documentLabel)
    {
        var now = DateTime.Now;
        if (Timer.IsRunning || !Settings.SolidWorks.PromptWhenPaused) return;
        if (_prompt is { IsVisible: true }) return;                       // er staat al een vraag open
        if (_solidWorksMutedOn == DateOnly.FromDateTime(now)) return;      // "vandaag niet meer"
        if (now < _solidWorksQuietUntil) return;                          // net "Later" gekozen
        if (Timer.PausedAt is { } paused && now - paused < TimeSpan.FromMinutes(Settings.SolidWorks.PromptGraceMinutes))
            return;                                                       // net zelf gepauzeerd
        if (OwnedDialogOpen()) return;                                    // bv. bonkiezer of dagoverzicht open

        _solidWorksQuietUntil = now.AddMinutes(1); // niet elke paar seconden opnieuw
        Log.Info($"SolidWorks-activiteit tijdens pauze ({documentLabel})");
        var what = string.IsNullOrWhiteSpace(documentLabel) ? "in SolidWorks" : $"in SolidWorks ({documentLabel})";
        ShowPrompt($"Je werkt {what}, maar de teller staat {(Timer.Status == TimerState.Idle ? "nog niet aan" : "op pauze")}.\nTeller starten?",
            fromSolidWorks: true);
    }

    private bool OwnedDialogOpen() =>
        Windows.OfType<Window>().Any(w => w.IsVisible && w is BonPickerWindow or HoursDialog or DayOverviewWindow);

    private void ClosePrompt() => _prompt?.Close();

    // ---------- Bonnen ----------

    private Task? _bonLoading;

    /// <summary>
    /// Bonnen ophalen (uit Ridder of het bestand), hooguit om de 5 minuten opnieuw.
    /// Error = melding voor de gebruiker (leeg als alles goed ging).
    /// </summary>
    public async Task<(IReadOnlyList<BonInfo> Bons, string Error)> GetBonsAsync(bool forceRefresh = false)
    {
        if (forceRefresh || DateTime.Now - _bonCacheTime > TimeSpan.FromMinutes(5))
        {
            _bonLoading ??= LoadBonsAsync();
            try { await _bonLoading; }
            finally { _bonLoading = null; }
        }
        return (_bonCache, _bonError);
    }

    private async Task LoadBonsAsync()
    {
        try
        {
            _bonCache = await _bonSource.GetBonsAsync();
            _bonError = _bonSource.LastWarning;
            if (_bonError.Length > 0) Log.Info(_bonError);
        }
        catch (BonSourceException ex)
        {
            _bonError = ex.Message;
            if (ex.InnerException != null) Log.Error("Bonnen ophalen", ex);
        }
        catch (Exception ex)
        {
            Log.Error("Bonnen ophalen", ex);
            _bonError = "Bonnen konden niet opgehaald worden – tik het bonnummer in.";
        }
        _bonCacheTime = DateTime.Now;
    }

    /// <summary>Lijst alvast op de achtergrond ophalen zodat de bonkiezer meteen gevuld is.</summary>
    public void PreloadBons() => _ = GetBonsAsync();

    // ---------- Dagoverzicht ----------

    public void ShowOverview(DateOnly date, bool endOfDay = false)
    {
        if (_overview == null)
        {
            _overview = new DayOverviewWindow();
            _overview.Closed += (_, _) =>
            {
                _overview = null;
                Timer.Reload();
            };
        }
        _overview.Load(date, endOfDay);
        _overview.Show();
        _overview.Activate();
    }

    /// <summary>De dag laden: vandaag = hetzelfde object als de teller gebruikt (zodat niets verloren gaat).</summary>
    public DayLog LoadDay(DateOnly date) => date == Timer.Today.Date ? Timer.Today : Store.Load(date);

    public void SaveDay(DayLog day)
    {
        if (ReferenceEquals(day, Timer.Today)) Timer.Save();
        else Store.Save(day);
    }

    // ---------- Overige ----------

    public void ShowMainWindow()
    {
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void OnTimerChanged()
    {
        _window.Refresh();
        UpdateTray();
    }

    private void UpdateTray()
    {
        var total = Timer.TotalToday;
        var bon = Timer.CurrentBon;
        var text = bon != null
            ? $"Tijdsregistratie – {total:hh\\:mm} – {bon.Number}"
            : $"Tijdsregistratie – {total:hh\\:mm} – gepauzeerd";
        _tray?.Update(Timer.Status, text);
    }

    private void OnUpdateReady()
    {
        _window.Refresh();
        // Vlak na het opstarten en nog niet aan het tellen: meteen bijwerken, zo is iedereen snel up-to-date.
        if (!Timer.IsRunning && DateTime.Now - _startedAt < TimeSpan.FromMinutes(3) && _overview == null)
        {
            Log.Info("Update meteen toepassen bij opstart");
            Timer.SaveState();
            Updates.ApplyAndRestart();
            return;
        }
        _tray?.ShowBalloon("Update beschikbaar",
            $"Versie {Updates.ReadyVersion} wordt geïnstalleerd bij de volgende start (of via het menu ☰).");
    }

    public void OpenExportFolder()
    {
        Directory.CreateDirectory(Settings.ResolvedExportFolder);
        Process.Start(new ProcessStartInfo(Settings.ResolvedExportFolder) { UseShellExecute = true });
    }

    public void OpenUserSettings()
    {
        Directory.CreateDirectory(Paths.DataFolder);
        if (!File.Exists(Paths.UserSettings))
        {
            File.WriteAllText(Paths.UserSettings,
                """
                {
                  // Persoonlijke instellingen. Deze overschrijven de gedeelde instellingen.
                  // Alle mogelijke instellingen: zie appsettings.json in de programmamap.
                  // Na wijzigen: ☰ > Herstarten.

                  // "EmployeeName": "Voornaam Achternaam",
                  // "EndOfDay": "16:30",
                  // "PauseOnLock": true
                }
                """);
        }
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Paths.UserSettings}\"") { UseShellExecute = true });
    }

    public void Restart()
    {
        Program.RestartRequested = true;
        RequestExit(askIfRunning: false);
    }

    public void RequestExit() => RequestExit(askIfRunning: true);

    private void RequestExit(bool askIfRunning)
    {
        if (askIfRunning && Timer.IsRunning &&
            MessageBox.Show("De teller loopt nog. Pauzeren en afsluiten?", "Tijdsregistratie",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        Timer.Pause("programma afgesloten");
        _window.AllowClose();
        Shutdown();
    }

    private void ListenForSecondInstance()
    {
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
        var thread = new Thread(() =>
        {
            while (_showSignal.WaitOne())
                Dispatcher.BeginInvoke(ShowMainWindow);
        }) { IsBackground = true, Name = "ToonVenster" };
        thread.Start();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (Timer.IsRunning) Timer.Pause(e.ReasonSessionEnding == ReasonSessionEnding.Logoff ? "afgemeld" : "pc afgesloten");
        _window.AllowClose();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tick?.Stop();
        if (Timer.IsRunning) Timer.Pause("programma afgesloten");
        Timer.State.WindowLeft = _window.Left;
        Timer.State.WindowTop = _window.Top;
        Timer.SaveState();
        _solidWorks?.Dispose();
        _power?.Dispose();
        _tray?.Dispose();
        if (!Program.RestartRequested) Updates.ApplyOnExit();
        Log.Info("Afgesloten");
        base.OnExit(e);
    }
}
