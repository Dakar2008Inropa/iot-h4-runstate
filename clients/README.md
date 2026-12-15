# RunState Integration — DevBuildRunner & ATRunner

Apps beholder egne navne. Integration med enheden hedder **RunState**.

## Princip

- Begge apps deler **samme** RunState-enhed via RunState Bridge  
- **Kun én ad gangen** (exclusive lock)  
- Begge RGB blinker under `running`  
- Rød/grøn = resultat  
- Kan slås fra: **Enable RunState**

## Flow (Enable RunState = on)

```text
1. POST running  (RunState API)
2a. 204 → start build/test
2b. 409 → kør alligevel, send ikke flere status-kald
3. Ved slut → ok / fail   (frigiver låsen — idle er valgfrit)
4. 503 → soft-fail / vis at enheden mangler (efter settings)
```

## Settings (i apps — færdig 11. dec. 2026)

Begge apps har **Settings → RunState lamp**:

| Felt | Betydning |
|------|-----------|
| Enable RunState | Til/fra |
| Bridge URL | Default `http://127.0.0.1:5179` |
| Busy (409) | Aldrig blokér build/run — kun skip status til lampen |

Kilde: `E:\Development\DevBuildRunner` og `E:\Development\ATRunner` (egne repoer — ikke dette RunState-repo).

## Klientkode

`RunStateClient.cs` her er referenceskopi. De rigtige ligger i apps’ne. Flow: `TryRunning` før start → `ReportOk`/`ReportFail` ved slut → valgfri `ReportIdle`. Sources: `devbuildrunner` / `atrunner`.

## Test

Se `docs/TESTPLAN-APPS.html` (service, én-ad-gangen, busy begge veje, fail).
