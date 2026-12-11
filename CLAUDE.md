# CLAUDE.md – Tijdsregistratie

Dit bestand beschrijft het hele project voor wie (mens of Claude) er verder aan werkt: wat het programma doet, waarom het zo gebouwd is, waar alles staat en hoe je bouwt, test en uitbrengt.

- Handleiding voor gebruikers en beheerder: [INSTALLATIE.md](INSTALLATIE.md)
- Kort overzicht: [README.md](README.md)

---

## 1. Doel en eisen

Een klein Windows-programma waarmee medewerkers (tekenaars/engineers, klein team < 15 personen) hun tijd per **productiebon** bijhouden. Fase 2 is het wegschrijven van de uren naar **Ridder iQ** (het ERP-pakket).

Eisen van de opdrachtgever, chronologisch:

1. Klein venster dat **altijd op de voorgrond** staat, met **start/pauze** en een **teller**.
2. Bij het **starten** moet je een **productiebon** kiezen.
3. Bij het **openen van een SolidWorks-bestand** komt er een **markering** op de registratie, met nummer en omschrijving. Zo kan een registratie later **gesplitst** worden als een bestand bij een ander project hoort.
   - Eerst gold dit alleen voor tekeningen (`.slddrw`). Later is dat uitgebreid naar **alle SolidWorks-bestanden**: ook onderdelen (`.sldprt`) en samenstellingen (`.sldasm`).
4. De teller **pauzeert automatisch** bij laptop dichtklappen, slaapstand en om **12:00**.
5. Een **melding "Teller starten?"** komt bij het heropenen, om **12:30** en 's **morgens** bij de start.
6. Op het **einde van de dag** volgt een **overzicht** ter controle, met de vraag om **uren aan te vullen** als het totaal **< 8 u** is.
7. Fase 1 **zonder Ridder-export**: de uren gaan naar **Excel**. De Ridder-export komt later.
8. **Eenvoudig te updaten** voor collega's; updates worden bijgehouden en gepusht via **GitHub**.
9. **Bonnen uit Ridder** halen, met kiezen op **klantnaam, omschrijving of order-/bonnummer**.
10. Werk je **in SolidWorks** terwijl de teller **gepauzeerd** is, dan komt er een **melding met de vraag om de teller te starten**.

Alle tekst in het programma, in de documentatie en in het commentaar is **Nederlands** (Vlaams: "Goeiemorgen", "dagoverzicht"). Houd dat zo.

---

## 2. Repository, versies en uitrol

- GitHub: **https://github.com/edouarddenys/Tijdsregistratie-Ridder**. De repository is **publiek**: daardoor werken de updates zonder token.
- **Zet nooit bedrijfsgegevens in de repository**: geen servernamen, wachtwoorden of netwerkpaden. Die horen in het gedeelde instellingenbestand op het netwerk (zie §5).
- Uitgebrachte versies:

  | Versie | Inhoud |
  |---|---|
  | 1.0.0 | Fase 1: teller, pauzes, meldingen, SolidWorks-markeringen (tekeningen), dagoverzicht, Excel, updates |
  | 1.1.0 | Bonnen uit de Ridder-database of een Excel-export, zoeken op klant/omschrijving/nummer, markeringen voor alle SolidWorks-bestanden, gedeeld instellingenbestand |
  | 1.2.0 | Vraag om de teller te starten bij werken in SolidWorks tijdens een pauze |

### Een nieuwe versie uitbrengen

Er zijn twee manieren:

- **Via de website:** GitHub → **Actions** → **Bouwen en publiceren** → **Run workflow**, met een **hoger** versienummer (bv. `1.2.1`).
- **Via de API** (zo deed Claude het vanuit een cloudsessie, want `gh workflow run` gebruikt GraphQL en dat is daar geblokkeerd):
  ```bash
  gh api -X POST repos/edouarddenys/tijdsregistratie-ridder/actions/workflows/release.yml/dispatches -f ref=main -f 'inputs[versie]=1.2.1'
  ```

Een tag `v1.2.1` pushen werkt ook.

De workflow [`.github/workflows/release.yml`](.github/workflows/release.yml) draait op `windows-latest` en doet het volgende:

1. `dotnet test`.
2. `dotnet publish` (self-contained, win-x64), met `-p:Version` en `-p:UpdateRepoUrl=<repo-url>`. Die URL wordt via `AssemblyMetadata` in de exe gebakken.
3. Alleen bij een release:
   - `vpk download github` haalt de vorige release op, voor de delta-update;
   - `vpk pack`;
   - `vpk upload github --publish`.

Een gewone push naar `main` bouwt en test alleen, en bewaart de build 7 dagen als artifact.

**Velopack** (bibliotheek en `vpk`-tool) staat vast op **1.2.161**. De bibliotheek in `Tijdsregistratie.App.csproj` en `VELOPACK_VERSION` in de workflow moeten **gelijk blijven**.

### Hoe updates op de pc's werken (`UpdateService`, `App.OnUpdateReady`)

- Velopack installeert per gebruiker in `%LOCALAPPDATA%\Tijdsregistratie\` (`current\` + een vaste starter-exe). Er zijn geen adminrechten nodig. De installer zet een snelkoppeling op het bureaublad en in het Startmenu.
- Het programma controleert 5 s na de start en daarna elke 3 uur op updates, en downloadt een nieuwe versie op de achtergrond.
- Wanneer de update geïnstalleerd wordt:
  - **meteen** (installeren + herstarten), als het programma < 3 min draait, de teller stilstaat en het dagoverzicht niet open is;
  - anders bij de **volgende start**, want Velopack past een gedownloade update toe bij het opstarten;
  - of via ☰ → *Update naar versie … installeren* (het menu toont dan **☰•**);
  - bij het afsluiten gebeurt dat stil via `WaitExitThenApplyUpdates`.
- In een ontwikkelversie (niet via de Setup geïnstalleerd) staan updates uit.

---

## 3. Architectuur

```
Tijdsregistratie.sln
├─ src/Tijdsregistratie.Core/        net8.0 – logica zonder Windows, volledig getest
├─ src/Tijdsregistratie.App/         net8.0-windows – WPF + WinForms (alleen het tray-icoon), Velopack
├─ tests/Tijdsregistratie.Core.Tests xUnit – 33 tests
├─ voorbeeld/                        bonnen.csv, instellingen.json (gedeeld instellingenbestand)
├─ .github/workflows/release.yml
├─ README.md, INSTALLATIE.md, CLAUDE.md
```

### Core (`src/Tijdsregistratie.Core`)

| Bestand | Inhoud |
|---|---|
| `Models.cs` | `BonInfo(Number, Description, Customer, OrderNumber)` (record), `Segment` (start/einde/bon/opmerking; `End == null` = loopt), `Mark` (SolidWorks-markering; `Kind` = Tekening/Onderdeel/Samenstelling), `ManualEntry` (aangevulde uren zonder tijden), `DayLog` (één dag). De rekenproperties `Bon` en `Kind` hebben `[JsonIgnore]`. |
| `Clock.cs` | `IClock` / `SystemClock`. **Gebruik altijd `IClock`** in Core, zodat de logica testbaar blijft. |
| `AppSettings.cs` | Alle instellingen met standaardwaarden. Laadt in lagen: `LoadLayered(appsettings, user)` voegt json-objecten samen, met namen hoofdletterongevoelig en commentaar toegestaan. Tijden staan als `"HH:mm"` (`TimeOnly`), enums als tekst. |
| `DayStore.cs` | `JsonDayStore`: één json per dag in `%APPDATA%\Tijdsregistratie\dagen\jjjj-mm-dd.json`, plus `state.json` (`RuntimeState`: `LastSeen`, recente bonnen, afgevuurde planningsmomenten, vensterpositie). Schrijft atomair (tmp + move). Een beschadigd bestand wordt bewaard als `.beschadigd-*`. |
| `TimerService.cs` | De teller. `Start(bon)` sluit een eventueel open segment en opent een nieuw. `Pause(reden, at?)` sluit op het werkelijke tijdstip; segmenten < 30 s worden weggegooid. `Tick()` (elke seconde vanuit de UI) doet drie dingen: **gap-detectie** (> 2 min geen tick terwijl de teller liep = de pc sliep → pauze op de laatste tick + `GapDetected`), de **dagwissel** (pauze om middernacht) en een **heartbeat** (`LastSeen` elke 30 s). `RecoverOpenSegments()` sluit na een crash open segmenten op `LastSeen`. `Start` zet `ExportedAt = null`. `PausedAt` = laatste pauze in deze sessie. |
| `ScheduleService.cs` | Vaste momenten, elk één keer per werkdag. De sleutels worden bewaard, dus ook na een herstart gaat niets dubbel af. `MorningPrompt` [ochtend, 12:00), `LunchPause` [12:00, 12:30), `LunchPrompt` [12:30, 14:30), `EndOfDay` ≥ 16:30. Gemiste vensters gaan niet meer af: zo wordt er geen pauze om 12:00 gedaan als de pc pas om 12:45 opengaat. |
| `SplitService.cs` | `SplitAt`, `AssignRange(day, from, to?, bon)` (tijd van→tot naar een andere bon; `to == null` = tot het einde van het segment), `NextMarkInSegment`, `MergeAdjacent`. |
| `BonSource.cs` | `IBonSource`. `FileBonSource` (xlsx/csv; kolommen herkend op kopnaam, zonder kop A=bon, B=omschrijving, C=klant, D=order; leest ook als het bestand open staat). `RidderDatabaseBonSource` (SQL Server, instelbare query, **alleen SELECT/WITH**: `IsSelectOnly` strip commentaar en strings en weigert insert/update/delete/merge/drop/alter/create/truncate/exec/grant/into). `CachingBonSource` (laatste lijst in `bonnen-cache.json`, als terugval zonder netwerk). `BonSearch` (alle zoekwoorden moeten voorkomen; velden Alles/Klant/Omschrijving/Nummer; exact bonnummer eerst). `BonSourceException` = melding voor de gebruiker. |
| `ExcelExporter.cs` | `ITimesheetExporter`. `ExcelExporter` (ClosedXML) maakt per medewerker per maand `Timesheet_<naam>_<jjjj-mm>.xlsx`: blad **Uren** (Datum, Medewerker, Bon, Ordernummer, Klant, Omschrijving, Start, Einde, Uren, SolidWorks-bestanden, Opmerking) en blad **Per bon** (totalen). Opnieuw exporteren vervangt de regels van die datum en medewerker. Bestaande regels worden **op kopnaam** gelezen (oude kolom "Tekeningen" wordt herkend), zodat bestanden van oudere versies blijven werken. Bladen worden telkens opnieuw aangemaakt. Is het bestand open in Excel, dan volgt een `TimesheetExportException` met een duidelijke melding. |

### App (`src/Tijdsregistratie.App`)

| Bestand | Inhoud |
|---|---|
| `Program.cs` | Eigen `Main`: **eerst `VelopackApp.Build()…Run()`**, met hooks die de autostart zetten of weghalen. Daarna een single-instance-mutex; een tweede start stuurt een `EventWaitHandle`-signaal zodat het bestaande venster naar voren komt. Daarna `App.Run()`. Zet `RestartRequested` → start opnieuw via de starter. |
| `App.xaml(.cs)` | De **controller**: laadt de instellingen, maakt de services, bevat de 1 s-`DispatcherTimer` (`OnTick`: `Timer.Tick`, `Schedule.Tick`, herinnering na "Later", updatecheck), handelt de planningsmomenten af, `OnAway`/`OnBack` (power), `OnSolidWorksActivity`, de prompt, de bonnen-cache (5 min), het dagoverzicht en het afsluiten. `ShutdownMode=OnExplicitShutdown`. Onverwachte fouten → log + MessageBox, en het programma loopt door. |
| `Services/PowerMonitor.cs` | `SystemEvents.PowerModeChanged` (slaapstand), `SessionSwitch` (vergrendelen/ontgrendelen, als `PauseOnLock`), `SessionEnding`, en `RegisterPowerSettingNotification(GUID_LIDSWITCH_STATE_CHANGE)` via `WM_POWERBROADCAST` op het hwnd van het hoofdvenster (deksel; de eerste melding na registratie wordt genegeerd). Geeft de events `Away(reden, tijd)` en `Back(reden)` op de UI-thread. |
| `Services/SolidWorksWatcher.cs` | Pollt elke `PollSeconds` op een threadpool-timer. Zie §4. |
| `Services/UpdateService.cs` | Velopack `UpdateManager` + `GithubSource` (repo uit de instelling of uit de ingebakken `AssemblyMetadata`). |
| `Services/TrayIcon.cs` | WinForms `NotifyIcon`. Het icoon wordt bij runtime getekend (een klokje in de statuskleur: groen = loopt, oranje = pauze, grijs = niet gestart), dus er is geen .ico nodig. |
| `Services/Support.cs` | `Paths` (data, instellingen, log, versie, ingebakken repo-URL), `Log` (`%APPDATA%\Tijdsregistratie\log.txt`, max 1 MB, daarna `.old`), `AutoStart` (`HKCU\…\Run`, wijst naar de Velopack-starter). |
| `Views/TimerWindow` | Het kleine venster: zonder rand, `Topmost`, versleepbaar, positie wordt onthouden, Alt+F4 verbergt alleen. Knoppen ▶/⏸, ⇄, ☰ (menu: dagoverzicht, vorige dag, map met timesheets, persoonlijke instellingen, bonnen vernieuwen, update, herstarten, afsluiten, versie). |
| `Views/BonPickerWindow` | Bonkiezer: ListView met de kolommen Bon/Order/Klant/Omschrijving, een zoekveld en *Zoeken in* (Alles/Klantnaam/Omschrijving/Bon-/ordernummer). Recente bonnen (★) staan bovenaan, aangevuld met de actuele gegevens. Klik op een kolomkop om te sorteren, ↻ vernieuwt, "+ nieuw bonnummer gebruiken". Toont max. 500 resultaten. |
| `Views/PromptWindow` | Melding rechtsonder (`ShowActivated=false` + taakbalk laten knipperen, dus geen focus stelen). Knoppen: "▶ Verder op <laatste bon>", "Andere bon…", "Later", en alleen bij een SolidWorks-vraag "Vandaag niet meer". |
| `Views/DayOverviewWindow` | Dagoverzicht. Bevat: navigatie per datum; een DataGrid met registraties (start/einde bewerkbaar, met validatie via exceptions in `SegmentRow`); markeringen rechts met "Vanaf dit bestand → andere bon…"; "Splitsen op tijdstip…"; "Bon wijzigen…"; aangevulde uren; en "Controleren en opslaan in Excel". Voor **vandaag** gebruikt het venster **hetzelfde `DayLog`-object als de teller** (`App.LoadDay`), zodat er niets verloren gaat. Elke wijziging zet `ExportedAt = null`. |
| `Views/HoursDialog` | Uren ingeven als `1,5`, `1.5` of `1:30`. |
| `appsettings.json` | Gedeelde standaardinstellingen **met uitleg in het commentaar**. Komt in de installatie terecht en wordt bij elke update overschreven. |

### Projectinstellingen om te onthouden

- `Tijdsregistratie.App.csproj`:
  - `EnableWindowsTargeting=true`, zodat het ook op Linux bouwt;
  - `UseWPF` + `UseWindowsForms`. Omdat WinForms alleen voor het tray-icoon dient, gelden `<Using Remove="System.Windows.Forms" />` en `<Using Remove="System.Drawing" />`, plus `<Using Include="System.IO" />`, want WPF-projecten importeren `System.IO` niet automatisch;
  - `NoWarn WFAC010`: de DPI-instelling staat in `app.manifest` (PerMonitorV2), en dat is nodig voor WPF.
- AssemblyName is `Tijdsregistratie` en de Velopack packId is `Tijdsregistratie`. **Verander die niet**: anders werken updates en de autostart niet meer.
- Core-pakketten: ClosedXML 0.105.1 en Microsoft.Data.SqlClient 8.0.0. Test: xUnit.

---

## 4. Gedrag in detail

### Teller en automatische pauzes

| Gebeurtenis | Gevolg |
|---|---|
| Slaapstand (`PowerModes.Suspend`) | pauze op het tijdstip van het event |
| Deksel dicht | pauze |
| Win+L / console loskoppelen (als `PauseOnLock`) | pauze |
| Afmelden / afsluiten (`SessionEnding`) | pauze + opslaan |
| > 2 min geen tick terwijl de teller liep (slaapstand die Windows niet meldde, bv. Modern Standby) | pauze op de laatste tick + vraag |
| 12:00 (`LunchStart`) | pauze + ballonmelding "Middagpauze" |
| Middernacht | pauze op het einde van de dag (23:59:59) |
| Crash of stroomuitval | bij de volgende start wordt het open segment gesloten op `LastSeen` (max. 30 s verlies) |

### Vragen "Teller starten?"

| Moment | Voorwaarde |
|---|---|
| Programma start | werkdag en de teller loopt niet. Zet daarna `MorningPrompt` als afgevuurd. |
| `MorningPromptTime` (07:00) | de teller loopt niet |
| Terug (ontwaken, deksel open, ontgrendelen) | werkdag, de teller loopt niet, en het is **niet** tijdens de middagpauze (dan wacht het tot 12:30) |
| 12:30 (`LunchEnd`) | de teller loopt niet |
| "Later" | herinnering na `RemindAgainMinutes` (15), op een werkdag vóór `EndOfDay` |
| **SolidWorks-activiteit tijdens een pauze** | zie hieronder |

Er is altijd maar **één** prompt-venster tegelijk; een nieuwe vraag hergebruikt het. `StartOn(bon)` sluit de prompt.

### SolidWorks (`SolidWorksWatcher`)

- Er is **geen add-in en geen SolidWorks-DLL** nodig. Het programma gebruikt late binding (COM via `dynamic`) en `GetActiveObject("SldWorks.Application")` via P/Invoke (`oleaut32`), omdat `Marshal.GetActiveObject` niet bestaat in .NET 8.
- Bij elke poll wordt eerst gekeken of het proces `SLDWORKS` bestaat, en daarna wat `ActiveDoc` is. Daarbij gelden deze regels:
  - Een **nieuw pad** = nieuw actief document. Is de extensie in `FileExtensions` (standaard `.slddrw`, `.sldprt`, `.sldasm`), dan volgt een `Mark`.
  - Het nummer is de bestandsnaam, of de eigenschap uit `DrawingNumberProperty`.
  - De omschrijving komt uit `DescriptionProperty`. Achtereenvolgens geprobeerd:
    1. de algemene eigenschap;
    2. de eigenschap van de **actieve configuratie**;
    3. bij een tekening die van het model van het eerste aanzicht (`GetFirstView().GetNextView().ReferencedDocument`, met `ReferencedConfiguration`).

    Waarden met `$PRP` tellen als leeg.
  - Een nieuw, nog niet opgeslagen document (zonder pad) telt wel als activiteit, maar krijgt geen markering.
- Markeringen worden alleen opgeslagen als de teller loopt, tenzij `MarkWhilePaused`. `TimerService.AddMark` ontdubbelt: hetzelfde pad binnen 1 min telt één keer.
- Bij `StartOn` wordt het **op dat moment open bestand** (`CurrentMark`) meteen gemarkeerd.
- **Activiteit** (`Activity`-event) betekent:
  - een ander actief document. De eerste meting na het opstarten telt niet, want SolidWorks stond toen al open;
  - **of** SolidWorks is het voorgrondvenster (`GetForegroundWindow`) **en** er was muis- of toetsenbordinvoer binnen `PollSeconds + 2` s (`GetLastInputInfo`).
- `App.OnSolidWorksActivity` toont de vraag "Je werkt in SolidWorks (…), maar de teller staat op pauze. Teller starten?", **behalve** in deze gevallen:
  - de teller loopt al, of `PromptWhenPaused` staat uit;
  - er staat al een prompt open;
  - de gebruiker koos vandaag "Vandaag niet meer";
  - de stille periode na "Later" loopt nog (max(5, `RemindAgainMinutes`) min);
  - het is < `PromptGraceMinutes` (2) na een pauze;
  - de bonkiezer, het uren-dialoogvenster of het dagoverzicht staat open;
  - er werd minder dan 1 min geleden al gevraagd.
- Fouten van COM (SolidWorks bezet of een dialoogvenster open) worden één keer gelogd en daarna genegeerd. Draait SolidWorks **als administrator** en het programma niet, dan lukt COM niet. De activiteit via het voorgrondvenster werkt dan nog wel.

### Dagoverzicht en Excel

- Opent automatisch om `EndOfDay` (16:30), of via ☰.
- Bij opslaan gebeurt het volgende, in deze volgorde:
  1. Loopt de teller nog, dan vraagt het programma om te stoppen.
  2. Is het totaal < `MinimumHoursPerDay`, dan volgt (eventueel herhaaldelijk) de vraag *Ja = aanvullen / Nee = toch opslaan / Annuleren*. Bij aanvullen wordt het tekort voorgesteld.
  3. De export gebeurt, `ExportedAt` wordt gezet, en het programma vraagt of het bestand geopend mag worden.
- Bij het opstarten worden dagen van de laatste 31 dagen gemeld die wel data hebben maar nog niet geëxporteerd zijn.

### Bonnen

- `BonSource` is `"Bestand"` (`BonListPath`, xlsx/csv) of `"RidderDatabase"` (`RidderDatabase.ConnectionString` + `.Query`).
- **Ridder iQ heeft geen openbare REST-API.** De officiële weg is de apart gelicentieerde Ridder-SDK. Daarom leest het programma de bonnen **alleen-lezend uit de SQL Server-database**:
  - met Windows-aanmelding (`Integrated Security`), dus zonder wachtwoord;
  - de query moet de kolommen `AS Bonnummer`, `AS Omschrijving`, `AS Klant` en `AS Ordernummer` teruggeven.
- De voorbeeldquery in `voorbeeld/instellingen.json` (`R_JOBORDER` / `R_ORDER` / `R_RELATION`, `PK_R_*` / `FK_*`) is **niet geverifieerd** tegen een echte Ridder-database. IT of de Ridder-partner moet de tabel- en veldnamen en het filter op "open" controleren.
- De lijst wordt hooguit om de 5 min opnieuw opgehaald (☰ → *Bonnen vernieuwen* of ↻ forceert het). Lukt dat niet, dan wordt de cache gebruikt en toont de bonkiezer een waarschuwing.

---

## 5. Instellingen

De lagen worden in deze volgorde geladen; een latere laag overschrijft een eerdere:

1. `appsettings.json` naast de exe (in de repository, **publiek**, met uitleg per instelling).
2. Het bestand uit `SharedConfigPath`, op een netwerkmap (bv. `\\SERVER\Tijdsregistratie\instellingen.json`; voorbeeld in `voorbeeld/instellingen.json`). Daar horen de **bedrijfsgegevens**: Ridder-verbinding, query, `ExportFolder`, `BonListPath`. Is het niet bereikbaar, dan gaat het programma stil verder zonder.
3. Persoonlijk: `%APPDATA%\Tijdsregistratie\settings.json` (☰ → *Persoonlijke instellingen*; daarna ☰ → *Herstarten*).

Belangrijke sleutels:

- `EmployeeName`
- `BonSource`, `BonListPath`, `RidderDatabase{ConnectionString, Query, TimeoutSeconds}`
- `ExportFolder` (omgevingsvariabelen zoals `%USERNAME%` mogen)
- `MorningPromptTime`, `LunchStart`, `LunchEnd`, `EndOfDay`, `MinimumHoursPerDay`, `WorkDays`
- `PauseOnLock`, `RemindAgainMinutes`, `StartWithWindows`
- `SolidWorks{Enabled, PollSeconds, FileExtensions, DrawingNumberProperty, DescriptionProperty, MarkWhilePaused, PromptWhenPaused, PromptGraceMinutes}`
- `UpdateRepoUrl`, `UpdateToken` (alleen voor een privé-repo)

Komt er een nieuwe instelling bij, voeg ze dan toe op vier plaatsen:

1. `AppSettings` (met standaardwaarde en doc-commentaar);
2. `appsettings.json` (met Nederlands commentaar);
3. indien relevant `voorbeeld/instellingen.json`;
4. de tabellen in README/INSTALLATIE.

---

## 6. Bouwen, testen en ontwikkelen

```bash
dotnet test
```
```bash
dotnet build
```
```bash
dotnet publish src/Tijdsregistratie.App/Tijdsregistratie.App.csproj -c Release -r win-x64 --self-contained true -o publish
```

- **Op Windows** volstaat Visual Studio 2022 of de .NET 8 SDK.
- **Op Linux (cloudsessie)**:
  - De Ubuntu-`dotnet-sdk-8.0` (apt) mist `Microsoft.NET.Sdk.WindowsDesktop`, dus de WPF-app bouwt daarmee **niet**. Gebruik de officiële SDK:
    ```bash
    curl -sSL https://dot.net/v1/dotnet-install.sh -o dotnet-install.sh
    ```
    ```bash
    bash dotnet-install.sh --channel 8.0 --install-dir /root/.dotnet
    ```
    Zet daarna `PATH=/root/.dotnet:$PATH` en `DOTNET_ROOT=/root/.dotnet`.
  - Daarvoor moet de host `builds.dotnet.microsoft.com` toegelaten zijn in de netwerkinstellingen van de omgeving.
  - Core en de tests draaien op Linux. De app **bouwt** er wel, maar kan er niet draaien.
  - Een installer testen op Linux kan met `dotnet tool install -g vpk --version 1.2.161`, gevolgd door `vpk "[win]" pack …`.
- Grep de compileruitvoer op `" error "` of op `Error(s)`, niet op `error`: anders mis je fouten of krijg je valse treffers.
- De **Windows-specifieke delen** (vensters, power/deksel, SolidWorks, tray, updates) hebben **geen automatische tests**. Test die handmatig op een Windows-pc (zie de checklist hieronder).

### Conventies

- Logica die zonder Windows kan, hoort in **Core**, met **tests** (gebruik `FakeClock` en `TempDir` uit `CoreTests.cs`).
- Geen secrets of bedrijfsgegevens in de repo; zie §5.
- Teksten voor gebruikers zijn kort, Nederlands en zonder jargon. Foutmeldingen zeggen wat de gebruiker kan doen.
- Alles wat het programma doet, wordt kort gelogd met `Log.Info` / `Log.Error`.
- Commits: in het Nederlands, met een beschrijvende titel en opsomming.
- Na een wijziging die gebruikers merken: werk README/INSTALLATIE (en dit bestand) bij en breng een nieuwe versie uit (§2).

### Handmatige testchecklist (Windows)

1. Installeren via de Setup: het venster verschijnt rechtsboven, met de vraag "Teller starten?".
2. ▶ → een bon kiezen (zoeken op klant/omschrijving/nummer) → de teller loopt (groen). Controleer ook ⇄ (wisselen) en ⏸ (pauze).
3. Win+L, deksel dicht/open, slaapstand: de teller pauzeert en "Welkom terug" verschijnt.
4. SolidWorks: open een tekening, onderdeel en samenstelling met de teller aan → markeringen in het dagoverzicht (met type). Pauzeer, wacht > 2 min, en klik in SolidWorks → de SolidWorks-vraag verschijnt, en "Vandaag niet meer" werkt.
5. Dagoverzicht:
   - tijden aanpassen;
   - "Vanaf dit bestand → andere bon";
   - splitsen op tijdstip;
   - aanvullen < 8 u;
   - opslaan → Excel met de juiste kolommen;
   - opnieuw opslaan → geen dubbele regels.
6. ☰ → *Bonnen vernieuwen*, met Ridder-database of bestand. Zonder netwerk → cache + waarschuwing.
7. Updates: breng een hogere versie uit → ☰ → *Controleren op updates* → *Update installeren*.

---

## 7. Open punten en ideeën

- **Fase 2 – uren naar Ridder iQ:** een `RidderExporter : ITimesheetExporter`. Doe dat bij voorkeur **niet** rechtstreeks in de database, maar via de Ridder-SDK (licentie) of een import die Ridder zelf verwerkt. Nodig:
  - de tabellen en velden van de urenregistratie;
  - de koppeling Windows-gebruiker ↔ Ridder-medewerker;
  - eventueel een bewerking of werkpost per bon;
  - een testadministratie.
- De Ridder-query is nog **te verifiëren** bij de klant.
- De installer is niet **digitaal ondertekend**, dus Windows SmartScreen waarschuwt. Een code-signing-certificaat kan via `vpk pack --signTemplate`.
- De GitHub Actions gebruiken `actions/*@v4`, en GitHub waarschuwt dat Node 20 uitgefaseerd wordt. Op termijn moet naar nieuwere versies van die actions.
- Mogelijke uitbreidingen:
  - een instellingenvenster in de app in plaats van json in Kladblok;
  - een rapport over meerdere medewerkers;
  - een bewerking of werkpost kiezen per registratie.
