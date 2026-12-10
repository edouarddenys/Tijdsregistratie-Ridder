# Handleiding stap voor stap

Deze handleiding heeft vier delen:

- **Deel 1**: eenmalig klaarzetten op GitHub (alleen de beheerder, ±10 minuten)
- **Deel 2**: installeren op een pc (iedereen, ±2 minuten)
- **Deel 3**: dagelijks gebruik
- **Deel 4**: een nieuwe versie uitbrengen (beheerder)

Daarna volgt nog een stuk met oplossingen voor problemen.

Je hebt **geen** programmeerkennis of Visual Studio nodig. Alles gebeurt via de GitHub-website.

Projectpagina: **https://github.com/edouarddenys/Tijdsregistratie-Ridder**

---

## Deel 1 – Eenmalig klaarzetten (beheerder)

### Stap 1.1 – Een gedeeld instellingenbestand op het netwerk

Deze GitHub-repository is **publiek**. Bedrijfsgegevens zoals de databaseserver en de netwerkpaden zet je daarom **niet** op GitHub, maar in één bestand op jullie netwerk. Ook voordeel: wijzigingen gelden meteen voor iedereen (na een herstart van het programma), zonder nieuwe versie.

1. Maak een map, bv. `\\SERVER\Tijdsregistratie`.
   - Iedereen: **lezen**.
   - Alleen de beheerder: **schrijven**.
2. Kopieer [`voorbeeld/instellingen.json`](voorbeeld/instellingen.json) naar die map als `instellingen.json`.
3. Open het met Kladblok en pas het aan zoals beschreven in stap 1.2 en 1.3.
4. Laat het programma dit bestand vinden. Kies één van deze twee manieren:
   - **Voor iedereen tegelijk:** op GitHub, in `src/Tijdsregistratie.App/appsettings.json`, vul je bij `"SharedConfigPath"` het pad in. Schrijf elke backslash dubbel: `"\\\\SERVER\\Tijdsregistratie\\instellingen.json"`. Dit vraagt een nieuwe versie (Deel 4). Het pad van een netwerkmap is weinig gevoelig, maar wil je het niet publiek, gebruik dan de tweede manier.
   - **Per pc:** **☰** → *Persoonlijke instellingen…* en voeg dezelfde regel `"SharedConfigPath": "…"` toe.

### Stap 1.2 – Waar komen de productiebonnen vandaan?

Ridder iQ heeft geen openbare REST-API. Het programma kan de bonnen op twee manieren ophalen. In de bonkiezer kan je daarna zoeken op **klantnaam, omschrijving, bonnummer of ordernummer**.

**A. Rechtstreeks uit de Ridder-database (aanbevolen, altijd actueel)**

Ridder iQ bewaart alles in een Microsoft SQL Server-database. Het programma **leest** daar de bonnen uit, en schrijft er **nooit** iets in. Het aanvaardt ook alleen een SELECT-query.

Vraag aan **IT** of jullie **Ridder-partner**:
1. De **servernaam** en de **databasenaam** van Ridder.
2. **Leesrechten** voor de collega's met hun Windows-login (bv. via een AD-groep). Dan is er geen wachtwoord nodig. Nog beter: een aparte view met alleen de nodige kolommen.
3. De juiste **query** voor de open productiebonnen. Die moet vier kolommen teruggeven: `Bonnummer`, `Omschrijving`, `Klant` en `Ordernummer`.
   - In [`voorbeeld/instellingen.json`](voorbeeld/instellingen.json) staat een voorbeeldquery op `R_JOBORDER`, `R_ORDER` en `R_RELATION`.
   - **Laat die nakijken**: tabel- en veldnamen en het filter op "open" verschillen per Ridder-versie en inrichting.

Vul dan in `instellingen.json` in:
```json
"BonSource": "RidderDatabase",
"RidderDatabase": {
  "ConnectionString": "Server=SQLSERVER\\RIDDER;Database=BEDRIJF;Integrated Security=true;TrustServerCertificate=true;ApplicationIntent=ReadOnly",
  "Query": "SELECT … AS Bonnummer, … AS Omschrijving, … AS Klant, … AS Ordernummer FROM …"
}
```

Goed om te weten:
- De lijst wordt op elke pc bewaard. Thuis of zonder netwerk werkt de bonkiezer dus met de laatst opgehaalde lijst.
- Testen: open **☰** → *Bonnen vernieuwen*. Je ziet hoeveel bonnen er zijn, of de foutmelding.

**B. Uit een Excel-export (zonder databasetoegang)**

Laat Ridder regelmatig een lijst met open productiebonnen exporteren naar Excel of CSV, met een kopregel met (een deel van) deze kolommen: **Bonnummer, Ordernummer, Klant, Omschrijving**. De volgorde maakt niet uit. Zie [`voorbeeld/bonnen.csv`](voorbeeld/bonnen.csv).
```json
"BonSource": "Bestand",
"BonListPath": "\\\\SERVER\\Productie\\bonnen.xlsx"
```

Geen van beide ingesteld? Dan werkt het programma ook: je tikt het bonnummer dan zelf in.

### Stap 1.3 – Map voor de timesheets

Elke medewerker krijgt per maand één Excel-bestand: `Timesheet_<naam>_2026-12.xlsx`, met daarin ook de klant en het ordernummer.

- In `instellingen.json`: `"ExportFolder": "\\\\SERVER\\Uren\\%USERNAME%"`. Zo krijgt iedereen een eigen submap.
- Laat je dit leeg, dan komen de bestanden bij elke gebruiker in **Documenten\Tijdsregistratie**.

### Stap 1.4 – De eerste versie maken

1. Klik bovenaan op het tabblad **Actions**.
   - Vraagt GitHub om workflows in te schakelen, klik dan op de groene knop *I understand my workflows, go ahead and enable them*.
2. Klik links op **Bouwen en publiceren**.
3. Klik rechts op **Run workflow**, vul bij *Versienummer* **`1.0.0`** in en klik op de groene knop **Run workflow**.
4. Wacht ±5 minuten tot het bolletje **groen** ✔ wordt. Ververs de pagina gerust.
5. Klik nu op de projectpagina rechts op **Releases**. Daar staat **Tijdsregistratie 1.0.0**, met onder *Assets* het bestand **`Tijdsregistratie-win-Setup.exe`**.

Rood ✖ in plaats van groen? Klik erop en kijk welke stap mislukte. Zie ook [Problemen oplossen](#problemen-oplossen).

---

## Deel 2 – Installeren op een pc (iedereen)

1. Open **https://github.com/edouarddenys/Tijdsregistratie-Ridder/releases/latest**
2. Klik onder *Assets* op **`Tijdsregistratie-win-Setup.exe`** om het te downloaden.
3. Open het gedownloade bestand (dubbelklik, of klik er in de browser op).
4. Waarschijnlijk zegt Windows: **"Windows heeft uw pc beschermd"**. Het programma is niet "ondertekend", daarom deze waarschuwing.
   - Klik op **Meer informatie** → **Toch uitvoeren**.
5. Het programma installeert zich in een paar seconden, zonder vragen en zonder adminrechten, en start meteen. Het installeert:
   - in je eigen profiel (`%LOCALAPPDATA%\Tijdsregistratie`),
   - een snelkoppeling op het bureaublad en in het Startmenu,
   - het programma start voortaan **automatisch mee met Windows**.
6. Rechtsboven verschijnt het venstertje, en rechtsonder de vraag **"Goeiemorgen! Teller starten?"**.

Dat is alles. Updates komen voortaan vanzelf.

> **Tip:** wil je je eigen naam in de timesheet in plaats van je Windows-gebruikersnaam? Doe dan het volgende:
> 1. Klik in het venstertje op **☰** → **Persoonlijke instellingen…**.
> 2. In Kladblok haal je de `//` weg voor `"EmployeeName"` en vul je je naam in. Let op een komma tussen meerdere regels.
> 3. Sla het bestand op en kies **☰** → **Herstarten**.

### Verwijderen

Ga naar Windows-**Instellingen** → **Apps** → **Tijdsregistratie** → **Verwijderen**. Je geregistreerde uren blijven bewaard in `%APPDATA%\Tijdsregistratie`.

---

## Deel 3 – Dagelijks gebruik

### Het venstertje

```
 ●  02:15:40            [▶] [⇄] [☰]
 PB24001 – Frame transportband
```

| | |
|---|---|
| **●** | groen = teller loopt · oranje = gepauzeerd · grijs = vandaag nog niet gestart |
| **02:15:40** | totaal gewerkt vandaag |
| **▶ / ⏸** | starten (je kiest eerst de bon) / pauzeren |
| **⇄** | naar een andere bon overschakelen; de teller loopt gewoon verder |
| **☰** | menu: dagoverzicht, vorige dag nakijken, map met timesheets, instellingen, updates, afsluiten |

- Verslepen: klik ergens op het venster (niet op een knop) en sleep.
- Venster kwijt? Dubbelklik op het **klokje** in het systeemvak, rechtsonder bij de klok (eventueel onder het pijltje ^).

### Een bon kiezen

- Begin te typen: het programma zoekt in **bonnummer, ordernummer, klantnaam en omschrijving** tegelijk.
  - Meerdere woorden mogen, bv. `janssens trap`.
  - Wil je alleen in één veld zoeken? Kies rechts bij *Zoeken in*: **Klantnaam**, **Omschrijving** of **Bon-/ordernummer**.
- Klik op een kolomkop (Bon, Order, Klant, Omschrijving) om te sorteren.
- **↻ Vernieuwen** haalt de bonnen opnieuw op uit Ridder.
- ★ = bonnen die je recent gebruikte.
- Staat je bon er niet in? Tik het nummer volledig in en kies **"+ nieuw bonnummer gebruiken"**.
- Bevestig met **Enter** of een dubbelklik.

### Wat er vanzelf gebeurt

| Moment | Wat het programma doet |
|---|---|
| Opstarten / 7:00 | vraagt "Teller starten?" |
| Laptop dichtklappen, slaapstand, Win+L, afmelden | teller **pauzeert** (de tijd dat de pc sliep telt niet mee) |
| Laptop openklappen / ontgrendelen | vraagt "Welkom terug! Teller starten?" |
| 12:00 | teller **pauzeert** (middagpauze) |
| 12:30 | vraagt "Teller opnieuw starten?" |
| Tekening, onderdeel of samenstelling openen in SolidWorks | **markering** met nummer + omschrijving |
| Werken in SolidWorks terwijl de teller **gepauzeerd** is | vraagt "Je werkt in SolidWorks, maar de teller staat op pauze. Teller starten?" |
| 16:30 | **dagoverzicht** opent |

Bij de vraag "Teller starten?" heb je drie keuzes:

- **▶ Verder op …**: gaat verder op de laatst gebruikte bon.
- **Andere bon…**: kies een andere bon.
- **Later**: na 15 minuten vraagt het programma het opnieuw.
- **Vandaag niet meer** (alleen bij de SolidWorks-vraag): vandaag geen vragen meer bij werken in SolidWorks.

De SolidWorks-vraag komt als je een ander bestand opent, of als SolidWorks vooraan staat en je muis of toetsenbord gebruikt. Na zelf pauzeren wacht het programma eerst 2 minuten. Na "Later" wacht het 15 minuten.

### Het dagoverzicht (einde van de dag)

1. **Kijk de registraties na.** Dubbelklik op een start- of eindtijd om die te verbeteren (bv. `7:45`, `745` of `7.45`).
2. **Hoort een SolidWorks-bestand bij een ander project?**
   - Klik rechts in de lijst *Geopende SolidWorks-bestanden* op dat bestand (tekening, onderdeel of samenstelling).
   - Klik op **"Vanaf dit bestand → andere bon…"** en kies de juiste bon.
   - Kies **Ja** = alleen tot het volgende bestand, of **Nee** = tot het einde van dat blok.
3. Andere correcties:
   - **Bon wijzigen…**: geeft een registratie een andere bon.
   - **Splitsen op tijdstip…**: knipt een registratie in twee.
   - **Verwijderen**: haalt een registratie weg.
4. **"+ Uren aanvullen…"** is voor werk zonder teller, bv. een vergadering of een uur dat je vergat te starten.
5. Klik op **✔ Controleren en opslaan in Excel**.
   - Heb je minder dan **8 u**, dan vraagt het programma of je wil aanvullen.
   - De uren komen in `Timesheet_<naam>_<maand>.xlsx`, met de bladen *Uren* (detail) en *Per bon* (totalen).
   - Opnieuw opslaan vervangt de regels van die dag: er komt niets dubbel te staan.

Vergeten op te slaan? De volgende ochtend meldt het programma welke dagen nog openstaan. Via **☰** → *Vorige dag nakijken* of met de pijltjes ◀ ▶ in het overzicht ga je naar een andere dag.

---

## Deel 4 – Een nieuwe versie uitbrengen (beheerder)

Een nieuwe versie is nodig als de code of de gedeelde instellingen (`appsettings.json`) veranderd zijn.

1. GitHub → tabblad **Actions** → **Bouwen en publiceren** → **Run workflow**.
2. Vul een **hoger** versienummer in dan de vorige: `1.0.1`, `1.1.0`, …
3. **Run workflow** → wacht op het groene ✔.

Wat er daarna bij de collega's gebeurt:

- Het programma controleert bij het opstarten en elke 3 uur of er een nieuwe versie is, en downloadt die op de achtergrond.
- Is de pc net opgestart en loopt de teller nog niet, dan wordt de update **meteen** geïnstalleerd.
- Anders gebeurt dat bij de **volgende start**. Wie niet wil wachten, kiest **☰** → *Update naar versie … installeren*. In het menu staat dan een bolletje: **☰•**.
- Geregistreerde uren en persoonlijke instellingen blijven altijd behouden.

---

## Problemen oplossen

| Probleem | Oplossing |
|---|---|
| Windows blokkeert de installer | **Meer informatie** → **Toch uitvoeren** (zie Deel 2). Blokkeert de virusscanner van het bedrijf het, vraag IT om een uitzondering voor `%LOCALAPPDATA%\Tijdsregistratie`. |
| "Bonnenlijst niet gevonden" | Klopt het pad (met dubbele `\\`)? Kan je de map openen in Verkenner? |
| "Kon … niet opslaan. Staat het bestand open in Excel?" | Sluit de timesheet in Excel en klik opnieuw op opslaan. |
| Geen markeringen van SolidWorks | De teller moet lopen. Draait SolidWorks *als administrator*, dan kan het programma het niet uitlezen: start SolidWorks normaal. Een nieuw, nog niet opgeslagen bestand krijgt geen markering. |
| SolidWorks-vraag is storend | Kies **Vandaag niet meer**, of zet `"PromptWhenPaused": false` onder `"SolidWorks"` in je persoonlijke instellingen. `"PromptGraceMinutes"` bepaalt hoe lang na het pauzeren er niets gevraagd wordt. |
| Omschrijving is leeg | De eigenschap heet bij jullie anders dan `Description`. Pas `"DescriptionProperty"` aan (onder `"SolidWorks"` in `instellingen.json` of `appsettings.json`). |
| "Ridder-database niet bereikbaar of query ongeldig" | De melding zegt meer. Vaak heeft de gebruiker geen leesrechten (IT), klopt de server/database in `ConnectionString` niet, of de query (laat ze testen in SQL Server Management Studio). |
| "De Ridder-query geeft geen kolom 'Bonnummer' terug" | Zet `AS Bonnummer` achter het veld met het bonnummer in de query. |
| Bonkiezer toont "lijst van … wordt gebruikt" | De bron (Ridder/netwerk) was niet bereikbaar; de laatst opgehaalde lijst wordt gebruikt. |
| GitHub Action mislukt (rood ✖) bij *Velopack-pakket maken* | Ga naar **Settings** → **Actions** → **General** → *Workflow permissions* → **Read and write permissions** → **Save** en probeer opnieuw. |
| Updates komen niet binnen | **☰** → *Controleren op updates* toont de reden. De firewall moet `github.com` en `objects.githubusercontent.com` toelaten. |
| Iets anders | Kijk in `%APPDATA%\Tijdsregistratie\log.txt`. Plak die regel in Verkenner om de map te openen. |
