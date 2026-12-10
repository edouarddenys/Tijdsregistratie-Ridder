# Tijdsregistratie

Klein Windows-programma om de tijd per productiebon bij te houden.

- Een klein venster staat altijd op de voorgrond, met een teller, start/pauze (▶/⏸), "andere bon" (⇄) en een menu (☰).
- Bij het starten kies je de **productiebon**, rechtstreeks **uit Ridder iQ** (alleen-lezen uit de SQL-database) of uit een Excel-export. Je zoekt op **klantnaam, omschrijving, bon- of ordernummer**. Recent gebruikte bonnen staan bovenaan, en een nieuw nummer intikken mag ook.
- Wordt er in **SolidWorks** een tekening, onderdeel of samenstelling geopend, dan komt er een **markering** met het nummer en de omschrijving. Zo kan je in het dagoverzicht tijd die bij een ander project hoort aan de juiste bon toewijzen. Werk je in SolidWorks terwijl de teller gepauzeerd is, dan vraagt het programma of de teller weer mag starten.
- **Automatisch pauzeren** gebeurt bij laptop dichtklappen, slaapstand, vergrendelen (Win+L, instelbaar), afmelden/afsluiten en om **12:00**.
- **Meldingen "Teller starten?"** komen 's morgens bij het opstarten of om 7:00, na het openklappen of ontgrendelen, en om **12:30**. "Later" herinnert opnieuw na 15 minuten.
- Om **16:30** volgt het **dagoverzicht**: tijden nakijken en aanpassen, splitsen op een tekening, en uren aanvullen (bij minder dan 8 u krijg je die vraag zelf). Daarna wordt alles **opgeslagen in Excel**.
- **Updates** gaan via GitHub Releases. Iedereen krijgt een nieuwe versie automatisch.

> 👉 **Stap-voor-stap handleiding (installeren, gebruiken, nieuwe versie uitbrengen): [INSTALLATIE.md](INSTALLATIE.md)**
>
> Installer downloaden: **https://github.com/edouarddenys/Tijdsregistratie-Ridder/releases/latest** → `Tijdsregistratie-win-Setup.exe`

> Het **wegschrijven** van de uren naar Ridder iQ volgt in een tweede fase. Nu gaan de uren naar Excel. Zie [Ridder-koppeling](#ridder-koppeling).

---

## Voor collega's: installeren en gebruiken

1. Download **`Tijdsregistratie-win-Setup.exe`** van de laatste release op de GitHub-pagina van dit project (rubriek *Releases*), of haal het van de gedeelde map waar de beheerder het zet.
2. Dubbelklik het bestand. Er zijn geen adminrechten nodig: het programma installeert in je eigen profiel, start mee met Windows en zet een snelkoppeling op het bureaublad.
3. Het venstertje verschijnt rechtsboven. Je kan het verslepen, en de positie wordt onthouden.

| Knop | Betekenis |
|---|---|
| ▶ / ⏸ | Teller starten (eerst een bon kiezen) of pauzeren |
| ⇄ | Overschakelen naar een andere bon (de teller loopt verder) |
| ☰ | Dagoverzicht, vorige dag nakijken, map met timesheets, instellingen, updates, afsluiten |
| ● kleur | groen = loopt · oranje = gepauzeerd · grijs = nog niet gestart |

**Dagoverzicht**
- Dubbelklik op een start- of eindtijd om ze te verbeteren (bv. `08:15`, `815` of `8.15`).
- Hoort een tekening bij een ander project? Selecteer ze rechts in de lijst en klik **"Vanaf deze tekening → andere bon…"**. Je kiest dan of de tijd tot de volgende tekening telt of tot het einde van dat blok.
- **"Splitsen op tijdstip…"** doet hetzelfde zonder tekening.
- **"+ Uren aanvullen…"** voegt uren toe zonder start- en eindtijd (bv. overleg, werkplaats).
- **"Controleren en opslaan in Excel"** schrijft de dag naar `Timesheet_<naam>_<jjjj-mm>.xlsx`. Opnieuw opslaan vervangt de regels van die dag, zodat er niets dubbel komt te staan.
- Dagen die nog niet opgeslagen zijn, worden de volgende ochtend gemeld.

De gegevens per dag staan in `%APPDATA%\Tijdsregistratie\dagen\` (json) en het logbestand in `%APPDATA%\Tijdsregistratie\log.txt`.

---

## Voor de beheerder

### Eenmalig: project op GitHub zetten

1. Maak op GitHub een nieuwe repository, bv. `tijdsregistratie`.
   - **Publiek** is het eenvoudigst: de pc's halen updates op zonder wachtwoord. De code bevat geen bedrijfsgegevens, want die staan in de instellingen.
   - **Privé** kan ook: maak dan een *fine-grained personal access token* met enkel **Contents: Read-only** op deze repository en zet die in `appsettings.json` bij `"UpdateToken"`.
2. Push deze map naar die repository:
   ```bash
   git remote add origin https://github.com/<eigenaar>/tijdsregistratie.git
   ```
   ```bash
   git push -u origin main
   ```
3. Pas eerst `src/Tijdsregistratie.App/appsettings.json` aan (zie hieronder) en maak dan de eerste release (volgende stap).

### Een (nieuwe) versie uitbrengen

Op GitHub: tabblad **Actions** → **Bouwen en publiceren** → **Run workflow** → versienummer invullen (bv. `1.0.1`) → **Run workflow**.
Een tag pushen werkt ook (`git tag v1.0.1` en daarna `git push origin v1.0.1`).

De GitHub Action (`.github/workflows/release.yml`) test, bouwt en publiceert automatisch een release met:
- `Tijdsregistratie-win-Setup.exe`: de installer voor nieuwe collega's,
- de update-pakketten (volledig en delta).

Draaiende programma's controleren elke 3 uur op updates, en ook bij het opstarten. Een update wordt op de achtergrond gedownload en geïnstalleerd:
- **meteen**, als het programma net opgestart is en de teller nog niet loopt (dus meestal 's morgens),
- anders bij de **volgende start**, of als de gebruiker in ☰ op *"Update naar versie … installeren"* klikt.

Gebruik telkens een hoger versienummer (`1.0.1`, `1.1.0`, …). Een gewone push naar `main` bouwt en test alleen.

### Instellingen

Er zijn drie lagen. Een latere laag overschrijft een eerdere:
1. `src/Tijdsregistratie.App/appsettings.json`: in de repository (**publiek**: geen servernamen of wachtwoorden). Alle instellingen staan hier, met uitleg.
2. Het gedeelde bestand uit `SharedConfigPath` op het bedrijfsnetwerk: Ridder-database, paden. Zie [`voorbeeld/instellingen.json`](voorbeeld/instellingen.json). Wijzigingen gelden na een herstart van het programma, zonder nieuwe versie.
3. Persoonlijk: ☰ → *Persoonlijke instellingen* (`%APPDATA%\Tijdsregistratie\settings.json`).

De belangrijkste:

| Instelling | Uitleg |
|---|---|
| `BonSource` | `"RidderDatabase"` (rechtstreeks uit Ridder) of `"Bestand"` (Excel/CSV) |
| `RidderDatabase.ConnectionString` / `.Query` | SQL Server-verbinding (Windows-aanmelding) en een SELECT met `AS Bonnummer`, `AS Omschrijving`, `AS Klant`, `AS Ordernummer` |
| `BonListPath` | Excel/CSV met kopregel Bonnummer, Ordernummer, Klant, Omschrijving |
| `ExportFolder` | Map voor de timesheets. Leeg = *Documenten\Tijdsregistratie*. |
| `LunchStart` / `LunchEnd` / `EndOfDay` / `MorningPromptTime` | Vaste momenten (`"12:00"`, …) |
| `MinimumHoursPerDay` | Onder dit aantal uren vraagt het programma om aan te vullen (8) |
| `PauseOnLock` | Pauzeren bij vergrendelen (Win+L) |
| `SolidWorks.FileExtensions` | Standaard `.slddrw`, `.sldprt` en `.sldasm` |
| `SolidWorks.DrawingNumberProperty` / `DescriptionProperty` | Eigenschappen voor het nummer (leeg = bestandsnaam) en de omschrijving. Is de omschrijving leeg, dan wordt die van de actieve configuratie gebruikt, of bij een tekening die van het onderliggende model. |

### Ontwikkelen

- Visual Studio 2022 of `dotnet` SDK 8 op Windows. Open `Tijdsregistratie.sln`.
- `src/Tijdsregistratie.Core`: logica zonder Windows (teller, planning, splitsen, Excel, bonnen uit Ridder/bestand, zoeken), met unit tests in `tests/`:
  ```bash
  dotnet test
  ```
- `src/Tijdsregistratie.App`: WPF-app (vensters, tray-icoon, slaapstand/deksel, SolidWorks, updates).
- In de ontwikkelversie zijn updates uitgeschakeld (die werken alleen na installatie via de Setup).

#### SolidWorks
Het programma leest elke 3 s het actieve document in een draaiende SolidWorks via COM, zonder add-in of SolidWorks-DLL's. Draait SolidWorks *als administrator*, dan kan het programma het niet uitlezen. Start SolidWorks dan normaal.

### Ridder-koppeling

Ridder iQ heeft geen openbare REST-API. De officiële weg naar Ridder is de (apart gelicentieerde) Ridder iQ SDK.

- **Bonnen ophalen (klaar):** `RidderDatabaseBonSource` leest met een instelbare SELECT-query rechtstreeks uit de SQL Server-database van Ridder iQ. Het is alleen-lezen, en de query wordt gecontroleerd op SELECT. `CachingBonSource` bewaart de laatste lijst voor gebruik zonder netwerk.
- **Uren wegschrijven (fase 2):** via `ITimesheetExporter` (vandaag `ExcelExporter`). Schrijven gebeurt beter **niet** rechtstreeks in de database, maar via de Ridder iQ SDK of een import die Ridder zelf verwerkt. Bespreek met de Ridder-partner: SDK-licentie, tabellen en velden voor urenregistratie, de koppeling Windows-gebruiker ↔ Ridder-medewerker, en een testadministratie.
