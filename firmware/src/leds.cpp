#include "leds.h"

#include <Arduino.h>

#include "config.h"
#include "light_map.h"
#include "pin_map.h"

namespace runstate {
namespace {

// 8-bit PWM via analogWrite (LEDC under the hood on ESP32 Arduino 3.x).
// That gives 256 levels per channel → up to 256³ ≈ 16.7M colors on each RGB.

constexpr Rgb8 kOff{};

bool g_inTest = false;
uint8_t g_runningPhase = 0;
bool g_failLit = false;
uint32_t g_phaseAccumMs = 0;

void write_pwm(uint8_t pin, uint8_t duty)
{
    if (pin == 0) {
        return;
    }
    analogWrite(pin, duty);
    // ESP32 LEDC can leave a faint drive at duty 0 — force hard LOW when off.
    if (duty == 0) {
        pinMode(pin, OUTPUT);
        digitalWrite(pin, LOW);
    }
}

void write_status_red(bool on)
{
    write_pwm(pin_map_active().red, on ? light_map_red_pwm() : 0);
}

void write_status_green(bool on)
{
    write_pwm(pin_map_active().green, on ? light_map_green_pwm() : 0);
}

void write_rgb(uint8_t pinR, uint8_t pinG, uint8_t pinB, Rgb8 color)
{
    write_pwm(pinR, color.r);
    write_pwm(pinG, color.g);
    write_pwm(pinB, color.b);
}

void show_rgb(const PinMap& map, Rgb8 rgb1, Rgb8 rgb2)
{
    write_rgb(map.rgb1R, map.rgb1G, map.rgb1B, rgb1);
    write_rgb(map.rgb2R, map.rgb2G, map.rgb2B, rgb2);
}

void all_off()
{
    const PinMap& map = pin_map_active();
    write_pwm(map.red, 0);
    write_pwm(map.green, 0);
    show_rgb(map, kOff, kOff);
}

void show_test_role(LedRole role)
{
    all_off();
    const PinMap& map = pin_map_active();
    const LightConfig& light = light_map_active();

    switch (role) {
    case LedRole::Red:
        write_status_red(true);
        break;
    case LedRole::Green:
        write_status_green(true);
        break;
    case LedRole::Rgb1:
        write_rgb(map.rgb1R, map.rgb1G, map.rgb1B, light.rgb1);
        break;
    case LedRole::Rgb2:
        write_rgb(map.rgb2R, map.rgb2G, map.rgb2B, light.rgb2);
        break;
    default:
        // Single RGB channel die: use shared RGB brightness (blue level) when discrete.
        {
            const uint8_t level = light_map_middle() == MiddleKind::Rgb
                ? light.rgb1.b
                : 255;
            write_pwm(pin_map_get(role), level == 0 ? 255 : level);
        }
        break;
    }
}

void show_running_pattern()
{
    const PinMap& map = pin_map_active();
    const LightConfig& light = light_map_active();
    write_status_red(false);
    write_status_green(false);

    const bool phaseOn = (g_runningPhase % 2u) == 0u;

    if (light.mode == LightMode::Sync) {
        // SYNC — both RGBs blink on/off together.
        show_rgb(map, phaseOn ? light.rgb1 : kOff, phaseOn ? light.rgb2 : kOff);
        return;
    }

    // SEQ — alternate which RGB is lit.
    show_rgb(map, phaseOn ? light.rgb1 : kOff, phaseOn ? kOff : light.rgb2);
}

}  // namespace

void leds_begin()
{
    g_inTest = false;
    g_runningPhase = 0;
    g_failLit = false;
    g_phaseAccumMs = 0;
    all_off();
}

void leds_apply_state(DeviceState state)
{
    if (g_inTest) {
        return;
    }

    g_runningPhase = 0;
    g_failLit = true;
    g_phaseAccumMs = 0;

    switch (state) {
    case DeviceState::Idle:
        all_off();
        break;
    case DeviceState::Ok:
        all_off();
        write_status_green(true);
        break;
    case DeviceState::Fail:
        all_off();
        write_status_red(true);
        break;
    case DeviceState::Running:
        show_running_pattern();
        break;
    }
}

void leds_tick(DeviceState state)
{
    if (g_inTest) {
        return;
    }

    if (state == DeviceState::Running) {
        g_phaseAccumMs += config::kTickIntervalMs;
        if (g_phaseAccumMs < light_map_run_ms()) {
            return;
        }
        g_phaseAccumMs = 0;
        ++g_runningPhase;
        show_running_pattern();
        return;
    }

    if (state == DeviceState::Fail) {
        g_phaseAccumMs += config::kTickIntervalMs;
        if (g_phaseAccumMs < light_map_fail_ms()) {
            return;
        }
        g_phaseAccumMs = 0;
        g_failLit = !g_failLit;
        write_status_red(g_failLit);
    }
}

void leds_enter_test(LedRole role)
{
    g_inTest = true;
    show_test_role(role);
}

void leds_exit_test()
{
    g_inTest = false;
    leds_apply_state(state_machine_state());
}

bool leds_in_test()
{
    return g_inTest;
}

}  // namespace runstate
