# RunState Firmware

Stack: **PlatformIO + Arduino-ESP32** — native **C++** (ikke C++/CLI).

## Byg / flash

```text
python -m platformio run -d firmware
python -m platformio run -d firmware -t upload
python -m platformio device monitor -d firmware -b 115200
```

Platform er **låst** i `platformio.ini`: `espressif32 @ 8.0.0` (Arduino-ESP32 3.3.x).

## Host unit tests (uden ESP32)

Unity-tests af `command_parser` via native env (genbruger `src/command_parser.cpp`).
Kræver host `gcc`/`g++` på PATH (fx MinGW-w64 på Windows).

```text
python -m platformio test -d firmware -e native
```

Dækker: PING/IDLE/RUNNING/OK/FAIL, TEST RED/OFF/bad role, unknown, too-long, empty.
Ringbuffer testes ikke her (kræver Arduino `portMUX`).

## Seriel smoke-test (efter flash)

```text
(boot)     → READY RunState/1.0 HW=MVP
PING       → PONG RunState/1.0 HW=MVP STATE=IDLE
RUNNING    → ACK RUNNING
FAIL       → ACK FAIL   (rød LED blinker når H1 er sat i)
IDLE       → ACK IDLE
TEST RED   → ACK TEST   (kun i Idle — ellers ERR BUSY)
TEST OFF   → ACK TEST
```

## Mappe

```text
firmware/
  platformio.ini
  include/   config.h pins.h protocol.h ringbuffer.h serial_rx.h
             blink_timer.h command_parser.h state_machine.h leds.h
  src/       main.cpp + matching .cpp files
  test/      Unity host tests (env:native)
```

Ingen ekstra biblioteker i **MVP**. Strip først i Fase 8.
