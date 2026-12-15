#include "light_map.h"

#include <Preferences.h>

#include "config.h"
#include "pin_map.h"
#include "protocol.h"

namespace runstate {
namespace {

LightConfig g_cfg{};
MiddleKind g_middle = MiddleKind::Rgb;
uint16_t g_runMs = config::kDefaultRunMs;
uint16_t g_failMs = config::kDefaultFailMs;
uint8_t g_redPwm = 255;
uint8_t g_greenPwm = 255;
LightMapSource g_source = LightMapSource::Default;
Preferences g_prefs;

// Discrete RGB hardware lock: RGB1 red die is dead — blue only (PWM level = brightness).
constexpr Rgb8 kLockedBlue{0, 0, 255};

Rgb8 blue_with_level(Rgb8 color)
{
    // Keep requested blue PWM as brightness; ignore R/G (hue lock).
    return Rgb8{0, 0, color.b};
}

LightConfig make_defaults()
{
    LightConfig cfg{};
    cfg.rgb1 = kLockedBlue;
    cfg.rgb2 = kLockedBlue;
    cfg.mode = LightMode::Seq;
    return cfg;
}

void force_blue(LightConfig* cfg)
{
    // Lock hue to blue but preserve stored blue PWM (brightness from NVS / SETLIGHT).
    cfg->rgb1 = blue_with_level(cfg->rgb1.b != 0 ? cfg->rgb1 : kLockedBlue);
    cfg->rgb2 = blue_with_level(cfg->rgb2.b != 0 ? cfg->rgb2 : kLockedBlue);
}

bool valid_mode(LightMode mode)
{
    return mode == LightMode::Seq || mode == LightMode::Sync;
}

bool valid_middle(MiddleKind middle)
{
    return middle == MiddleKind::Rgb || middle == MiddleKind::Strip;
}

bool valid_period(uint16_t ms)
{
    return ms >= config::kMinPeriodMs && ms <= config::kMaxPeriodMs;
}

bool read_nvs_u16(const char* key, uint16_t* out)
{
    if (!g_prefs.begin(kNvsNamespace, true)) {
        return false;
    }
    if (!g_prefs.isKey(key)) {
        g_prefs.end();
        return false;
    }
    const uint16_t raw = g_prefs.getUShort(key, 0);
    g_prefs.end();
    if (!valid_period(raw)) {
        return false;
    }
    *out = raw;
    return true;
}

bool read_nvs_u8(const char* key, uint8_t* out)
{
    if (!g_prefs.begin(kNvsNamespace, true)) {
        return false;
    }
    if (!g_prefs.isKey(key)) {
        g_prefs.end();
        return false;
    }
    *out = g_prefs.getUChar(key, 255);
    g_prefs.end();
    return true;
}

bool read_nvs_light(LightConfig* out)
{
    if (!g_prefs.begin(kNvsNamespace, true)) {
        return false;
    }
    const size_t len = g_prefs.getBytesLength(kNvsLightKey);
    if (len != sizeof(LightConfig)) {
        g_prefs.end();
        return false;
    }
    const size_t got = g_prefs.getBytes(kNvsLightKey, out, sizeof(LightConfig));
    g_prefs.end();
    return got == sizeof(LightConfig) && valid_mode(out->mode);
}

bool read_nvs_middle(MiddleKind* out)
{
    if (!g_prefs.begin(kNvsNamespace, true)) {
        return false;
    }
    if (!g_prefs.isKey(kNvsMiddleKey)) {
        g_prefs.end();
        return false;
    }
    const uint8_t raw = g_prefs.getUChar(kNvsMiddleKey, static_cast<uint8_t>(MiddleKind::Rgb));
    g_prefs.end();
    const auto middle = static_cast<MiddleKind>(raw);
    if (!valid_middle(middle)) {
        return false;
    }
    *out = middle;
    return true;
}

void apply_color_policy(LightConfig* cfg)
{
    if (g_middle == MiddleKind::Rgb) {
        force_blue(cfg);
    }
}

}  // namespace

void light_map_begin()
{
    g_cfg = make_defaults();
    g_middle = MiddleKind::Rgb;
    g_runMs = config::kDefaultRunMs;
    g_failMs = config::kDefaultFailMs;
    g_redPwm = 255;
    g_greenPwm = 255;
    g_source = LightMapSource::Default;

    MiddleKind loadedMiddle = MiddleKind::Rgb;
    const bool middleFromNvs = read_nvs_middle(&loadedMiddle);
    if (middleFromNvs) {
        g_middle = loadedMiddle;
    }

    uint16_t loadedRun = config::kDefaultRunMs;
    uint16_t loadedFail = config::kDefaultFailMs;
    const bool runFromNvs = read_nvs_u16(kNvsRunMsKey, &loadedRun);
    const bool failFromNvs = read_nvs_u16(kNvsFailMsKey, &loadedFail);
    uint8_t loadedRed = 255;
    uint8_t loadedGreen = 255;
    if (read_nvs_u8(kNvsRedPwmKey, &loadedRed)) {
        g_redPwm = loadedRed;
    }
    if (read_nvs_u8(kNvsGreenPwmKey, &loadedGreen)) {
        g_greenPwm = loadedGreen;
    }
    if (runFromNvs) {
        g_runMs = loadedRun;
    }
    if (failFromNvs) {
        g_failMs = loadedFail;
    }

    LightConfig loaded{};
    if (read_nvs_light(&loaded)) {
        g_cfg = loaded;
        apply_color_policy(&g_cfg);
        g_source = LightMapSource::Nvs;
    } else if (middleFromNvs || runFromNvs || failFromNvs) {
        g_source = LightMapSource::Nvs;
    }
}

const LightConfig& light_map_active()
{
    return g_cfg;
}

MiddleKind light_map_middle()
{
    return g_middle;
}

uint16_t light_map_run_ms()
{
    return g_runMs;
}

uint16_t light_map_fail_ms()
{
    return g_failMs;
}

uint8_t light_map_red_pwm()
{
    return g_redPwm;
}

uint8_t light_map_green_pwm()
{
    return g_greenPwm;
}

LightMapSource light_map_source()
{
    return g_source;
}

LightMapResult light_map_set_rgb1(Rgb8 color)
{
    if (g_middle == MiddleKind::Rgb) {
        g_cfg.rgb1 = blue_with_level(color);
    } else {
        g_cfg.rgb1 = color;
    }
    return LightMapResult::Ok;
}

LightMapResult light_map_set_rgb2(Rgb8 color)
{
    if (g_middle == MiddleKind::Rgb) {
        g_cfg.rgb2 = blue_with_level(color);
    } else {
        g_cfg.rgb2 = color;
    }
    return LightMapResult::Ok;
}

LightMapResult light_map_set_mode(LightMode mode)
{
    if (!valid_mode(mode)) {
        return LightMapResult::BadMode;
    }
    g_cfg.mode = mode;
    return LightMapResult::Ok;
}

LightMapResult light_map_set_middle(MiddleKind middle)
{
    if (!valid_middle(middle)) {
        return LightMapResult::BadMiddle;
    }
    g_middle = middle;
    apply_color_policy(&g_cfg);
    return LightMapResult::Ok;
}

LightMapResult light_map_set_run_ms(uint16_t ms)
{
    if (!valid_period(ms)) {
        return LightMapResult::BadPeriod;
    }
    g_runMs = ms;
    return LightMapResult::Ok;
}

LightMapResult light_map_set_fail_ms(uint16_t ms)
{
    if (!valid_period(ms)) {
        return LightMapResult::BadPeriod;
    }
    g_failMs = ms;
    return LightMapResult::Ok;
}

LightMapResult light_map_set_red_pwm(uint8_t duty)
{
    g_redPwm = duty;
    return LightMapResult::Ok;
}

LightMapResult light_map_set_green_pwm(uint8_t duty)
{
    g_greenPwm = duty;
    return LightMapResult::Ok;
}

LightMapResult light_map_save()
{
    if (!g_prefs.begin(kNvsNamespace, false)) {
        return LightMapResult::NvsError;
    }
    const size_t wrote = g_prefs.putBytes(kNvsLightKey, &g_cfg, sizeof(g_cfg));
    const size_t midOk = g_prefs.putUChar(kNvsMiddleKey, static_cast<uint8_t>(g_middle));
    const size_t runOk = g_prefs.putUShort(kNvsRunMsKey, g_runMs);
    const size_t failOk = g_prefs.putUShort(kNvsFailMsKey, g_failMs);
    const size_t redOk = g_prefs.putUChar(kNvsRedPwmKey, g_redPwm);
    const size_t greenOk = g_prefs.putUChar(kNvsGreenPwmKey, g_greenPwm);
    g_prefs.end();
    if (wrote != sizeof(g_cfg) || midOk != sizeof(uint8_t)
        || runOk != sizeof(uint16_t) || failOk != sizeof(uint16_t)
        || redOk != sizeof(uint8_t) || greenOk != sizeof(uint8_t)) {
        return LightMapResult::NvsError;
    }
    g_source = LightMapSource::Nvs;
    return LightMapResult::Ok;
}

LightMapResult light_map_load()
{
    MiddleKind loadedMiddle = MiddleKind::Rgb;
    const bool middleOk = read_nvs_middle(&loadedMiddle);
    uint16_t loadedRun = config::kDefaultRunMs;
    uint16_t loadedFail = config::kDefaultFailMs;
    const bool runOk = read_nvs_u16(kNvsRunMsKey, &loadedRun);
    const bool failOk = read_nvs_u16(kNvsFailMsKey, &loadedFail);
    uint8_t loadedRed = 255;
    uint8_t loadedGreen = 255;
    const bool redOk = read_nvs_u8(kNvsRedPwmKey, &loadedRed);
    const bool greenOk = read_nvs_u8(kNvsGreenPwmKey, &loadedGreen);
    LightConfig loaded{};
    const bool lightOk = read_nvs_light(&loaded);

    if (!middleOk && !lightOk && !runOk && !failOk && !redOk && !greenOk) {
        g_cfg = make_defaults();
        g_middle = MiddleKind::Rgb;
        g_runMs = config::kDefaultRunMs;
        g_failMs = config::kDefaultFailMs;
        g_redPwm = 255;
        g_greenPwm = 255;
        g_source = LightMapSource::Default;
        return LightMapResult::Ok;
    }

    if (middleOk) {
        g_middle = loadedMiddle;
    }
    if (runOk) {
        g_runMs = loadedRun;
    } else {
        g_runMs = config::kDefaultRunMs;
    }
    if (failOk) {
        g_failMs = loadedFail;
    } else {
        g_failMs = config::kDefaultFailMs;
    }
    g_redPwm = redOk ? loadedRed : 255;
    g_greenPwm = greenOk ? loadedGreen : 255;
    if (lightOk) {
        g_cfg = loaded;
    }
    apply_color_policy(&g_cfg);
    g_source = LightMapSource::Nvs;
    return LightMapResult::Ok;
}

LightMapResult light_map_reset()
{
    if (!g_prefs.begin(kNvsNamespace, false)) {
        return LightMapResult::NvsError;
    }
    g_prefs.remove(kNvsLightKey);
    g_prefs.remove(kNvsMiddleKey);
    g_prefs.remove(kNvsRunMsKey);
    g_prefs.remove(kNvsFailMsKey);
    g_prefs.remove(kNvsRedPwmKey);
    g_prefs.remove(kNvsGreenPwmKey);
    g_prefs.end();
    g_cfg = make_defaults();
    g_middle = MiddleKind::Rgb;
    g_runMs = config::kDefaultRunMs;
    g_failMs = config::kDefaultFailMs;
    g_redPwm = 255;
    g_greenPwm = 255;
    g_source = LightMapSource::Default;
    return LightMapResult::Ok;
}

const char* middle_kind_token(MiddleKind middle)
{
    switch (middle) {
    case MiddleKind::Strip:
        return protocol::kMiddleStrip;
    case MiddleKind::Rgb:
    default:
        return protocol::kMiddleRgb;
    }
}

}  // namespace runstate
