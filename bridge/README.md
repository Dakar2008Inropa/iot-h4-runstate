# RunState Bridge

**.NET 10** Minimal API — REST, lås, COM/tcp, SQLite-trafiklog. **Ingen UI.**

## Byg / kør

```text
dotnet build RunState.sln
dotnet run --project bridge/RunState.Bridge
```

Lytter på `http://127.0.0.1:5179`.

Port i `appsettings.json` → `Bridge:Port`:

- Hardware: `"COM3"` (eller din COM-port)
- Simulator: `"tcp://127.0.0.1:5180"`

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

`StatusLockTests` dækker låsetabellen i `docs/PROTOKOL.md`.

Se `docs/PLAN.md` Fase 3, `docs/ARKITEKTUR.md`, `docs/PROTOKOL.md`.
