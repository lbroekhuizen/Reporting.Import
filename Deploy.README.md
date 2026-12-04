# ReportsImport - gebruik van het conversiepakket

Dit pakket zet Crystal Reports (`.rpt`) om naar DevExpress XtraReports-layouts
(`.repx`). Het is bedoeld voor een aparte Windows-conversieserver.

**De omzetting is een hulpmiddel, geen garantie op een werkend of identiek
rapport.** Een opgeslagen `.repx` kan nog onvolledige formules, niet-omgezette
velden of tijdelijke aanduidingen bevatten. Gericht handwerk in de DevExpress
Report Designer en vergelijking met het originele rapport blijven nodig.

## 1. Vooraf

Deze handleiding gaat uit van een ingerichte conversieserver. Zie
[INSTALLATIE.md](INSTALLATIE.md) voor de eenmalige installatie, vereisten en
technische opstartproblemen.

## 2. Inhoud van het pakket

```text
README.md                Deze handleiding
INSTALLATIE.md           Inrichting en technische vereisten van de server
Convert-Reports.cmd      Start het PowerShell-script en houdt het venster open
Convert-Reports.ps1      Converteert een map met Crystal-rapporten
report-name-map.json     Koppeling tussen oorspronkelijke en nieuwe namen
bin\                     Converter en bijbehorende bestanden
  ReportsImport.exe
  ReportsImport.exe.config
Reports\Input\           Plaats hier de oorspronkelijke .rpt-bestanden
Reports\Output\          Hier verschijnen resultaten en conversion.log
```

De uitvoermap wordt aangemaakt als die nog niet bestaat. Bewaar de mapstructuur
van het pakket wanneer je het naar een andere server kopieert.

## 3. Snel starten

1. Kopieer het volledige pakket naar de conversieserver.
2. Plaats de `.rpt`-bestanden in `Reports\Input`. Submappen zijn toegestaan.
3. Dubbelklik op `Convert-Reports.cmd`.
4. Wacht tot `--- Run finished ---` en de samenvatting verschijnen. Het venster
   blijft open totdat je op een toets drukt.
5. Bekijk `Reports\Output\conversion.log` en controleer de gemaakte rapporten.

Het script doorzoekt de invoermap recursief, verwerkt alleen `.rpt`-bestanden
en behoudt de relatieve submappen in de uitvoer. De bronrapporten worden niet
gewijzigd. Bestaande `.repx`-bestanden worden overgeslagen en niet opnieuw
gecontroleerd of overschreven.

Voor een nieuwe conversiepoging, bijvoorbeeld na een converterwijziging, kun je
het beste een **nieuwe uitvoermap** gebruiken. Een herhaalde run met dezelfde
uitvoermap herstelt eerder opgeslagen rapporten met fouten niet automatisch.
Bewaar handmatig aangepaste rapporten apart.

Gebruik alleen vertrouwde scripts en bronrapporten.

## 4. Andere invoer- of uitvoermappen

Open PowerShell in de map van dit pakket:

```powershell
.\Convert-Reports.cmd `
  -InputFolder 'D:\Rapporten\Input' `
  -OutputFolder 'D:\Rapporten\Conversie-nieuw'
```

Je kunt ook rechtstreeks `.\Convert-Reports.ps1` uitvoeren met dezelfde
parameters. De standaardpaden zijn relatief aan de locatie van het script,
niet aan de huidige werkmap.

| Parameter | Betekenis | Standaard binnen dit pakket |
|---|---|---|
| `-InputFolder` | Bestaande map met bronrapporten | `Reports\Input` |
| `-OutputFolder` | Map voor layouts en logbestand | `Reports\Output` |
| `-Converter` | Volledig pad naar een andere `ReportsImport.exe` | `bin\ReportsImport.exe` |
| `-NameMap` | Pad naar een ander JSON-bestand met naamkoppelingen | `report-name-map.json` |

Gebruik aanhalingstekens rond paden met spaties. Invoer- en uitvoermappen mogen
niet gelijk zijn of binnen elkaar liggen. Symbolische koppelingen en junctions
worden niet als gewone rapportmappen verwerkt.

## 5. Bestandsnamen en subrapporten

`report-name-map.json` bepaalt de nieuwe naam voor bekende rapporten. Eventuele
achtervoegsels blijven behouden. Bijvoorbeeld:

```text
Input\Klant\Wlemoff-gesloten.SuperLease.rpt
Output\Klant\CarWise.LeaseWise.LeaseOfferte-gesloten.SuperLease.repx
```

Zonder passende koppeling blijft de oorspronkelijke naam behouden, met `.repx`
als extensie. Het script wijzigt de bronbestandsnaam niet.

Crystal-subrapporten worden als afzonderlijke `.repx`-bestanden naast het
hoofdrapport opgeslagen. Bewaar deze samen. Controleer bij verplaatsing van
resultaten ook de `ReportSourceUrl`-verwijzingen: de converter gebruikt absolute
paden voor de koppelingen naar subrapportbestanden.

## 6. Wat de converter doet

De converter leest via de Crystal API onder andere secties, groepen, objecten,
databronnen, parameters en formules. Waar ondersteund vertaalt hij deze naar
DevExpress-banden, tekst en velden, calculated fields, groepering, samenvattingen,
pagina-instellingen, afbeeldingen en subrapportbesturingselementen.

Hij vertaalt rapportdefinities; hij bootst de Crystal-verwerkingsengine niet na.
Hij maakt geen PDF ter controle en bewijst niet dat de databron bereikbaar is
of de uitvoer inhoudelijk klopt. De batch verwerkt alleen Crystal-rapporten.
Het EXE kan daarnaast SSRS `.rdl`/`.rdlc` verwerken; andere bronformaten vereisen
een daarvoor gebouwde configuratie.

## 7. Logbestand en resultaatcodes

Het batchscript schrijft meldingen naar het venster en naar `conversion.log`
in de gekozen uitvoermap. Het log wordt **aangevuld**, niet vervangen. Bekijk
daarom de laatste run tussen `--- Run started: ... ---` en `--- Run finished ---`.
Elke rapportmelding vermeldt de oorspronkelijke RPT-naam en de doelnaam.

| Code | Betekenis |
|---|---|
| `0` | Geen problemen gemeld bij de verwerkte rapporten. Dit bewijst geen inhoudelijke of visuele gelijkheid; overgeslagen bestanden zijn niet beoordeeld. |
| `2` | Minstens een layout opgeslagen met waarschuwingen of conversiefouten; geen rapport of batchoperatie mislukt. Controle en handwerk nodig. |
| `1` | Minstens een rapport of de batchverwerking is mislukt. |

Een samenvatting zoals `Converted: 10; with issues: 10; skipped: 0; failed: 0`
betekent dat tien hoofdlayouts zijn opgeslagen, **niet** dat ze foutloos werken.
`failed: 0` kan samengaan met formulefouten. Bekijk ook de regels
`Layout written; status: ...; errors: ...; warnings: ...` per rapport.

## 8. Bekende beperkingen

Dit is geen volledige lijst. De diagnostiek van het betreffende rapport blijft
leidend, ook wanneer een onderdeel hieronder als gedeeltelijk ondersteund staat.

| Onderdeel | Bekende beperking en benodigde controle |
|---|---|
| Crystal-functies | Alleen een deel is vertaald. Onder andere `Truncate` gaf bij de huidige proefrapporten een waarschuwing. Niet-herkende functies kunnen als `#NOT_SUPPORTED#` in de layout achterblijven. |
| Paginanummers in formules | `PageNumber` in een calculated-field-formule is niet ondersteund; onder andere de formule `Paraaf` gaf hierdoor een parserfout. Rechtstreekse paginanummervelden kunnen wel naar DevExpress page-info-controls worden vertaald. |
| Variabelen en formuleblokken | Alleen aantoonbaar formulelokale, ondersteunde patronen worden herschreven. `Global`/`Shared` en gedeelde toestand tussen formules worden niet nagebootst. Herhaalde niet-`Local` `NumberVar`-namen kunnen daarom worden afgewezen. |
| Bekende formulefouten | In een koopofferte gaven `BTWoverBPM`, `BTWoverHSB`, `BTWoverRB`, `BTWoverSVI` en `ComponentenZonderBTW` parserfouten. Die formules vereisen afzonderlijke beoordeling en zo nodig handmatige omzetting. |
| Evaluatievolgorde | Crystal-lees-, print-, groeps- en paginamomenten zijn niet gelijk aan DevExpress calculated-field-evaluatie. Visuele sectievolgorde garandeert geen formulevolgorde. Controleer afhankelijkheden en resetmomenten. |
| Samenvattingen en groepen | Niet alle samenvattingen of datumgroeperingsintervallen worden ondersteund. Running-total-objecten worden slechts gedeeltelijk vertaald; verwijzingen ernaar in formules niet. |
| Tekst met ingebedde velden | Onder andere conditionele opmaak, rich text, afkapping, witruimte, tabs, leesrichting en niet-opgeloste velden kunnen handwerk vragen. Oorspronkelijke verwijzingen zoals `{@Formule}` kunnen zichtbaar achterblijven. |
| Bedragen, datums en afronding | Systeemafhankelijke opmaak en niet-bewezen Crystal-afronding worden niet geraden. Getalverwijzingen kunnen daardoor onvertaald blijven. Controleer decimalen, valuta, rente, datums en null-waarden. |
| Speciale velden | Niet elk speciaal Crystal-veld heeft een equivalente context. Onder andere `DataDate` in ingebedde tekst kan onvertaald blijven. |
| Grafieken en kruistabellen | Grafieken worden niet gereconstrueerd. Kruistabellen kunnen als ongebonden pivot-grid-placeholder verschijnen; dit is geen functioneel omgezette kruistabel. |
| Databronnen | Niet alle ODBC-/OLE DB-providers of database-DLL's worden ondersteund. Meerdere verbindingen of stored procedures kennen beperkingen. SQL Expression Fields zijn niet ondersteund als databinding. Niet-opgeloste formulekolommen kunnen `null` worden. |
| Subrapporten | Koppelingen en filters worden alleen behouden als ze volledig oplosbaar zijn. Bij een niet-ondersteund filter of onopgeloste gekoppelde parameter kan de uitvoer van het subrapport worden onderdrukt. |
| Afbeeldingen en overige objecten | Ontbrekende of niet-leesbare afbeeldingsgegevens, uitsnijden en niet-ondersteunde objectsoorten vereisen controle. Er kunnen placeholders of niet-omgezette controls overblijven. |

De EXE-optie `/crystal:UnrecognizedFunctionBehavior=Ignore` implementeert een
ontbrekende functie niet. Hij laat de functienaam in de doeluitdrukking staan;
de doelapplicatie heeft dan mogelijk een passende custom function nodig. Gebruik
de optie niet om waarschuwingen te omzeilen zonder het resultaat te controleren.

## 9. Controle en handwerk

Alleen een `.repx` openen of opslaan is geen volledige functionele test.
Open de layout in de DevExpress Report Designer, beoordeel de meldingen en
herstel de niet-omgezette onderdelen. Test het rapport daarna ook in de
doelapplicatie, met de juiste databron en parameterwaarden.

Controleer na handmatige correcties met representatieve gegevens ten minste
de formules, btw en totalen, lege waarden, groepen, subrapporten, paginanummers,
pagina-einden en opmaak tegenover het originele Crystal-rapport.

## 10. Veelvoorkomende gebruiksvragen

| Melding of situatie | Actie |
|---|---|
| Een rapport wordt overgeslagen | Het doelbestand bestaat al. Gebruik voor een nieuwe poging een andere uitvoermap. |
| Er staat `with issues` maar er is wel een `.repx` | Dit is bewust: de layout is opgeslagen voor verdere correctie. Bekijk alle fout- en waarschuwingsregels. |
| Het rapport opent maar toont verkeerde of ontbrekende gegevens | Controleer databronnen, parameters, onvertaalde formules, bindings en eventuele onderdrukte subrapporten in de Designer en doelapplicatie. |

### Een enkel rapport rechtstreeks converteren

Voer vanuit de pakketmap uit en zorg dat de doelmap al bestaat:

```powershell
& .\bin\ReportsImport.exe `
  '/in:D:\Rapporten\Input\Voorbeeld.rpt' `
  '/out:D:\Rapporten\Controle\Voorbeeld.repx' `
  '/skipExisting:true'
```

Deze rechtstreekse aanroep gebruikt geen naamkoppelingen uit het JSON-bestand
en schrijft niet automatisch het batchlog. Laat `/skipExisting:true` niet
zomaar weg: zonder deze optie kan de EXE bestaande doelbestanden overschrijven.
