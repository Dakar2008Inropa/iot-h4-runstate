#pragma once

// Running-light colors (PWM RGB888) + SEQ/SYNC + middle hardware (RGB|STRIP).
// NVS when saved, else defaults. Discrete RGB locks colors to blue.

#include <stdint.h>

namespace runstate {

struct Rgb8 {
    uint8_t r;
    uint8_t g;
    uint8_t b;
};

enum class LightMode : uint8_t {
    Seq = 0,  // alternate RGB1 / RGB2
    Sync,     // both on together
};

// What is wired in the middle of the board (runtime choice in Desk).
enum class MiddleKind : uint8_t {
    Rgb = 0,   // 2× discrete RGB — blue-locked (dead red die)
    Strip = 1, // WS2812 strip — free colors (driver: Fase 8)
};

struct LightConfig {
    Rgb8 rgb1;
    Rgb8 rgb2;
    LightMode mode;
};

enum class LightMapSource : uint8_t {
    Default = 0,
    Nvs,
};

enum class LightMapResult : uint8_t {
    Ok = 0,
    BadColor,
    BadMode,
    BadMiddle,
    BadPeriod,
    BadDuty,
    NvsError,
};

constexpr char kNvsLightKey[] = "light";
constexpr char kNvsMiddleKey[] = "middle";
constexpr char kNvsRunMsKey[] = "runms";
constexpr char kNvsFailMsKey[] = "failms";
constexpr char kNvsRedPwmKey[] = "redpwm";
constexpr char kNvsGreenPwmKey[] = "greenpwm";

void light_map_begin();
const LightConfig& light_map_active();
MiddleKind light_map_middle();
uint16_t light_map_run_ms();
uint16_t light_map_fail_ms();
uint8_t light_map_red_pwm();
uint8_t light_map_green_pwm();
LightMapSource light_map_source();
LightMapResult light_map_set_rgb1(Rgb8 color);
LightMapResult light_map_set_rgb2(Rgb8 color);
LightMapResult light_map_set_mode(LightMode mode);
LightMapResult light_map_set_middle(MiddleKind middle);
LightMapResult light_map_set_run_ms(uint16_t ms);
LightMapResult light_map_set_fail_ms(uint16_t ms);
LightMapResult light_map_set_red_pwm(uint8_t duty);
LightMapResult light_map_set_green_pwm(uint8_t duty);
LightMapResult light_map_save();
LightMapResult light_map_load();
LightMapResult light_map_reset();

// Named (ORANGE/PINK/…) or 6-hex (FF8800). False → BadColor.
bool parse_rgb8(const char* token, Rgb8* out);
void format_rgb8(Rgb8 color, char out[7]);  // "RRGGBB\0"
const char* light_mode_token(LightMode mode);
const char* middle_kind_token(MiddleKind middle);

}  // namespace runstate
