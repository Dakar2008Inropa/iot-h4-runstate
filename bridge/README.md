# RunState Bridge

**.NET 10** Minimal API — REST, lås, COM/tcp, SQLite-trafiklog. **Ingen UI.**

## Byg / kør

```text
dotnet build RunState.sln
dotnet run --project bridge/RunState.Bridge
```

Lytter på `http://127.0.0.1:5179`.

Port i `appsettings.json` → `Bridge:Port`:

- Hardware plug-and-play: `"auto"` (finder RunState via USB + `READY`/`ID=`)
- Hardware cache: `"COM3"` (prøves først; rediscover hvis porten flytter sig)
- Simulator: `"tcp://127.0.0.1:5180"`
- Sticky board: `Bridge:PreferredDeviceId` (sættes automatisk efter første hit)

```powershell
Invoke-RestMethod http://127.0.0.1:5179/health
Invoke-RestMethod -Method POST -Uri http://127.0.0.1:5179/status `
  -ContentType application/json `
  -Body '{"source":"manual","state":"running"}'
```

## Endpoints

| Metode | Sti | Formål |
|--------|-----|--------|
| GET | `/health` | attached, espConnected, owner, busy, firmware |
| POST | `/status` | idle / running / ok / fail (+ exclusive lock) |
| POST | `/device/release` | luk COM til Desk/esptool |
| POST | `/device/attach` | åbn COM igen |

Trafiklog: `%LocalAppData%\RunState\traffic.db`

## Tests

```text
dotnet test RunState.sln
```
