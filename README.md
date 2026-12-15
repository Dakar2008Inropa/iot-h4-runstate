<p align="center">
  <img src="assets/BrandLogo.png" alt="RunState logo" width="220" />
</p>

<p align="center">
  <img src="assets/BrandTitle.png" alt="RunState" width="360" />
</p>

# RunState

**RunState** er en fysisk LED-statuslampe til software-builds og automatiske tests.

Når DevBuildRunner eller ATRunner kører, viser ESP32’en status med lys — ledig, i gang, ok eller fejl — så du kan se resultatet uden at stirre på skærmen.

## Hvad problemet er

Notifikationer på skærmen er nemme at overse. RunState flytter status ud i rummet: en lille lampe ved build-PC’en, som kolleger også kan aflæse.

## Sådan hænger det sammen

```text
DevBuildRunner / ATRunner / Desk
            │  HTTP (localhost)
            ▼
     RunState Bridge  (.NET 10)
            │  UART / USB
            ▼
     ESP32 firmware   (C++ / PlatformIO)
            │
            ▼
     LED’er (idle / running / ok / fail)
```

| Del | Rolle |
|-----|--------|
| **Firmware** | Tilstande, UART → ringbuffer, timer-interrupt, LED, NVS |
| **Bridge** | REST-API, busy-lås, COM/tcp, ResultHold (auto-idle ~120 s), trafiklog |
| **Desk** | Opsætning og test (WPF + WebView2) — pins, lys, flash, simulation |
| **Clients** | Tynde HTTP-kald fra DevBuildRunner / ATRunner |

Busy-regel: er lampen optaget, svarer Bridge `409` — **buildet kører alligevel**.

## Prototype (MVP)

**Kan**
- End-to-end: app/Desk → Bridge → ESP32 → LED
- Konfigurere GPIO og lysstyrke uden ny flash (NVS via Desk)
- Lås mellem apps + auto-idle efter resultat

**Kan ikke endnu**
- MQTT/cloud, XBee, OLED, LED-strip-driver, færdig kasse

## Stack

- **ESP32:** C++ · PlatformIO · Arduino-ESP32
- **PC:** C# · .NET 10 · Bridge (Minimal API) · Desk (WPF + WebView2)
- **Kommunikation:** UART (USB) · HTTP/REST på `127.0.0.1:5179`

## Mappeoversigt

| Mappe | Indhold |
|-------|---------|
| `firmware/` | ESP32-firmware (PlatformIO) |
| `bridge/` | RunState Bridge |
| `desk/` | RunState Desk |
| `clients/` | Integrations-eksempel / klientkode |
| `tests/` | .NET-tests |
| `assets/` | Logo og produkttitel til README |

Solution: `RunState.sln`

## Kom i gang (kort)

**Bridge + Desk (PC)**

```text
dotnet build RunState.sln
dotnet run --project bridge/RunState.Bridge
dotnet run --project desk/RunState.Desk
```

**Firmware (ESP32)**

```text
python -m platformio run -d firmware
python -m platformio run -d firmware -t upload
python -m platformio device monitor -d firmware -b 115200
```

Bridge default API: `http://127.0.0.1:5179`  
Uden hardware: Bridge kan pege på Desk’s virtuelle firmware (`tcp://127.0.0.1:5180`).

## Hardware-note

MVP: rød + grøn LED + 2× RGB på breadboard.  
På det aktuelle demo-board sidder komponenterne **direkte i breadboardet** (ingen jumper-ledninger). Pins kan mappes i Desk og gemmes i NVS.

## Status-lys

| Tilstand | Betydning | Lys |
|----------|-----------|-----|
| Idle | Ledig | Slukket |
| Running | Build/test kører | RGB-mønster |
| Ok | Succes | Grøn |
| Fail | Fejl | Rød (blink) |

## Principper

- KISS — få lag, få typer
- Fail fast — tydelige svar (`204`, `409 busy`, …)
- Interrupt gør kun det nødvendige (flag / ringbuffer); arbejde i main-loop

---

H4 IoT — Embedded Selvvalgt · produktnavn **RunState**
