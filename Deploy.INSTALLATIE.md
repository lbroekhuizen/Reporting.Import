# ReportsImport - installatie van de conversieserver

Deze handleiding is bedoeld voor degene die de Windows-conversieserver inricht.
Zie [README.md](README.md) voor het dagelijks gebruik en bekende
conversiebeperkingen.

## 1. Vereisten

- Een 64-bit Windows-installatie en .NET Framework 4.8.
- Windows PowerShell 5.1 voor het batchscript.
- Het volledige deploypakket, inclusief alle bestanden in `bin`.
- De SAP Crystal Reports-runtime voor .NET Framework, 64-bit, passend bij de
  gebruikte converterbuild. Deze build gebruikt Crystal Reports
  **13.0.40.5789 (SP40)**.
- Leesrechten op de invoermap en schrijfrechten op de uitvoermap.

**Visual Studio is niet nodig om de converter uit te voeren.** Bij SAP heet de
productlijn "Crystal Reports for Visual Studio", maar het afzonderlijke
runtime-/redistributablepakket is bedoeld voor machines waarop de applicatie
draait. De Visual Studio-ontwikkel-add-on is daarvoor niet nodig.

De DevExpress-assemblies worden vanuit `bin` geladen; een DevExpress-ontwikkel-
installatie is niet nodig om de meegeleverde converter uit te voeren. Voor
handmatige rapportaanpassingen is wel een passende Report Designer nodig.

Gebruik alle software volgens de bijbehorende licentievoorwaarden.

## 2. Server inrichten

1. Zorg dat .NET Framework 4.8 beschikbaar is.
2. Verkrijg de passende **SAP Crystal Reports SP40 CR Runtime 64-bit MSI** via
   de leverancier. Let op het verschil met de Visual Studio-ontwikkelinstaller.
3. Controleer de herkomst en digitale handtekening van het installatiebestand
   volgens het eigen beheerbeleid. Een geslaagde installatie is geen bewijs
   van authenticiteit.
4. Laat een beheerder de SAP-runtime installeren of een bestaande, passende
   installatie herstellen.
5. Kopieer het volledige deploypakket naar de server. Bewaar de mapstructuur,
   inclusief de complete map `bin`; kopieer niet alleen `ReportsImport.exe`.
6. Geef het uitvoerende account leesrechten op de invoer en schrijfrechten op
   de gewenste uitvoer. De invoermap moet bestaan; de uitvoermap wordt zo nodig
   door het script aangemaakt.
7. Test met een vertrouwd `.rpt`-bestand volgens [README.md](README.md).

Het installeren of herstellen van de runtime vereist doorgaans
administratorrechten. De converter zelf hoeft normaal gesproken niet als
administrator te worden uitgevoerd.

Alleen Crystal-DLL's naast het EXE-bestand zetten vervangt de SAP-runtime-
installatie niet. Ook native onderdelen en registraties zijn nodig. Een
32-bit runtime is niet voldoende voor deze converterbuild op een 64-bit server.

## 3. PowerShell en uitvoering

`Convert-Reports.cmd` start Windows PowerShell met `-NoProfile` en
`-ExecutionPolicy Bypass` voor uitsluitend het nieuw gestarte proces. De launcher
verandert geen permanente systeeminstelling. Organisatiebeleid, AppLocker of
vergelijkbare maatregelen kunnen uitvoering alsnog blokkeren; laat dit zo nodig
door de beheerder beoordelen in plaats van beveiligingsbeleid te omzeilen.

Gebruik alleen vertrouwde bronrapporten en scripts. De converter leest
bronrapporten met bibliotheken van derden.

## 4. Technische problemen oplossen

### log4net.dll wordt niet gevonden

Bijvoorbeeld:

```text
Kan bestand of assembly log4net, Version=2.0.12.0 ... niet laden.
```

Controleer of `bin\log4net.dll` aanwezig is naast `ReportsImport.exe`. Deze build
verwacht de assembly-identiteit:

```text
log4net, Version=2.0.12.0, Culture=neutral, PublicKeyToken=669e0ddf0bb1aa2a
```

Controleer vanuit de pakketmap:

```powershell
[Reflection.AssemblyName]::GetAssemblyName(
  (Resolve-Path .\bin\log4net.dll).Path
).FullName
```

Dit leest de assembly-identiteit; het is geen malware- of handtekeningcontrole.
Gebruik het volledige actuele deploypakket als bestanden ontbreken.

### Crystal Reports-runtime kan niet worden geladen

Bijvoorbeeld:

```text
An error has occurred while attempting to load the Crystal Reports runtime.
```

Controleer de geinstalleerde runtimeversie, de 64-bit architectuur, de volledigheid
van de installatie en de rechten op de Crystal-registersleutels. Laat zo nodig
de passende SAP-runtime installeren of herstellen. Visual Studio installeren
is op zichzelf geen oplossing voor deze melding.

### PowerShell-script wordt geblokkeerd

Controleer het organisatiebeleid en de status van bestanden die via een download
zijn verkregen. Laat de beheerder alleen vertrouwde bestanden toestaan volgens
het eigen beleid. Verlaag niet onnodig de permanente execution policy.

### Toegang geweigerd of ongeldige paden

Controleer de rechten van het account waarmee het script draait. Invoer en
uitvoer mogen niet overlappen. Het script accepteert geen symbolische
koppelingen of junctions in de invoer- of uitvoerpaden en slaat zulke items
binnen de invoermap over.

## 5. Installatiecontrole

Een test is technisch afgerond wanneer het batchlog eindigt met
`--- Run finished ---` en geen assembly- of runtime-laadfouten bevat.
Controleer daarnaast of de testlayout werkelijk is opgeslagen.

Waarschuwingen en formulefouten tijdens de omzetting zijn andere problemen dan
een ontbrekende runtime: een layout kan daarmee nog steeds worden opgeslagen.
Resultaatcode `2` betekent dat inhoudelijke controle nodig is, niet automatisch
dat de installatie fout is. Zie de gebruikshandleiding voor de betekenis van
de resultaatcodes en de bekende beperkingen.

## 6. Vereisten van de doelapplicatie

Dit staat los van de installatie van de conversieserver. Om de gemaakte `.repx`-
bestanden te gebruiken moet de doelapplicatie de passende DevExpress-onderdelen,
databronnen, verbindingsgegevens en parameters beschikbaar stellen.

De gegenereerde rapporten krijgen een verborgen objectparameter `MenuInfo` en
een scriptverwijzing naar `CarWise.DevCommon.dll`. De doelapplicatie moet die
parameter invullen en de assembly beschikbaar stellen. Sommige omgezette
integerdatumformules gebruiken scripts met
`CarWise.DevCommon.Functions.GetDateTimeFromInteger`; daarvoor moeten
rapportscripts in de doelapplicatie zijn toegestaan. Schakel scripts alleen in
voor vertrouwde rapporten.

Ontbrekende applicatieparameters `Afleverpakket` en `Brandstof` kunnen als
verborgen `Double`-parameters worden toegevoegd. Vul waar gebruikt de bedragen
exclusief btw in op het betreffende hoofd- of subrapport; er wordt niet
automatisch een koppeling tussen beide afgeleid.
