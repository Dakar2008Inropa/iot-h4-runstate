#pragma once

#include <stdint.h>

#include "light_map.h"

namespace runstate {

enum class Command : uint8_t {
    None = 0,
    Ping,
    Idle,
    Running,
    Ok,
    Fail,
    Test,
    TestOff,
    GetPins,
    SetPin,
    SavePins,
    LoadPins,
    ResetPins,
    GetLight,
    SetLight,
    SaveLight,
    LoadLight,
    ResetLight,
    Unknown,
    TooLong,
};

enum class LedRole : uint8_t {
    None = 0,
    Red,
    Green,
    Rgb1R,
    Rgb1G,
    Rgb1B,
    Rgb2R,
    Rgb2G,
    Rgb2B,
    Rgb1,  // composite lamp-test (all RGB1 channels)
    Rgb2,  // composite lamp-test (all RGB2 channels)
};

enum class LightSlot : uint8_t {
    None = 0,
    Rgb1,
    Rgb2,
    Mode,
    Middle,
    RunMs,
    FailMs,
    RedPwm,
    GreenPwm,
};

struct ParsedCommand {
    Command command;
    LedRole role;
    uint8_t gpio;
    LightSlot lightSlot;
    Rgb8 color;
    LightMode mode;
    MiddleKind middle;
    uint16_t periodMs;
    uint8_t duty;
    bool gpioOk;
    bool colorOk;
    bool modeOk;
    bool middleOk;
    bool periodOk;
    bool dutyOk;
};

// Parses one ASCII line without trailing CR/LF. Empty line → None.
ParsedCommand parse_command_line(const char* line);

const char* role_token(LedRole role);

}  // namespace runstate
