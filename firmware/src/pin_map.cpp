#include "pin_map.h"

#include <Arduino.h>
#include <Preferences.h>

#include "pins.h"

namespace runstate {
namespace {

PinMap g_map{};
PinMapSource g_source = PinMapSource::Default;
Preferences g_prefs;

PinMap make_defaults()
{
    PinMap map{};
    map.red = pins::kDefaultRed;
    map.green = pins::kDefaultGreen;
    map.rgb1R = pins::kDefaultRgb1R;
    map.rgb1G = pins::kDefaultRgb1G;
    map.rgb1B = pins::kDefaultRgb1B;
    map.rgb2R = pins::kDefaultRgb2R;
    map.rgb2G = pins::kDefaultRgb2G;
    map.rgb2B = pins::kDefaultRgb2B;
    return map;
}

uint8_t* pin_ptr(PinMap& map, LedRole role)
{
    switch (role) {
    case LedRole::Red:
        return &map.red;
    case LedRole::Green:
        return &map.green;
    case LedRole::Rgb1R:
        return &map.rgb1R;
    case LedRole::Rgb1G:
        return &map.rgb1G;
    case LedRole::Rgb1B:
        return &map.rgb1B;
    case LedRole::Rgb2R:
        return &map.rgb2R;
    case LedRole::Rgb2G:
        return &map.rgb2G;
    case LedRole::Rgb2B:
        return &map.rgb2B;
    default:
        return nullptr;
    }
}

bool has_duplicate(const PinMap& map)
{
    const uint8_t values[] = {
        map.red, map.green, map.rgb1R, map.rgb1G,
        map.rgb1B, map.rgb2R, map.rgb2G, map.rgb2B,
    };
    constexpr size_t kCount = sizeof(values) / sizeof(values[0]);
    for (size_t i = 0; i < kCount; ++i) {
        if (values[i] == pins::kUnusedPin) {
            continue;
        }
        for (size_t j = i + 1; j < kCount; ++j) {
            if (values[i] == values[j]) {
                return true;
            }
        }
    }
    return false;
}

bool all_allowed(const PinMap& map)
{
    const uint8_t values[] = {
        map.red, map.green, map.rgb1R, map.rgb1G,
        map.rgb1B, map.rgb2R, map.rgb2G, map.rgb2B,
    };
    constexpr size_t kCount = sizeof(values) / sizeof(values[0]);
    for (size_t i = 0; i < kCount; ++i) {
        if (!pins::isMappedPin(values[i])) {
            return false;
        }
    }
    return true;
}

void release_one(uint8_t gpio)
{
    if (gpio == pins::kUnusedPin) {
        return;
    }
    pinMode(gpio, INPUT);
}

void claim_one(uint8_t gpio)
{
    if (gpio == pins::kUnusedPin) {
        return;
    }
    pinMode(gpio, OUTPUT);
    digitalWrite(gpio, LOW);
}

void release_outputs(const PinMap& map)
{
    release_one(map.red);
    release_one(map.green);
    release_one(map.rgb1R);
    release_one(map.rgb1G);
    release_one(map.rgb1B);
    release_one(map.rgb2R);
    release_one(map.rgb2G);
    release_one(map.rgb2B);
}

void claim_outputs(const PinMap& map)
{
    claim_one(map.red);
    claim_one(map.green);
    claim_one(map.rgb1R);
    claim_one(map.rgb1G);
    claim_one(map.rgb1B);
    claim_one(map.rgb2R);
    claim_one(map.rgb2G);
    claim_one(map.rgb2B);
}

// Free any other role that currently owns gpio (set to unused).
void steal_gpio(PinMap& map, LedRole self, uint8_t gpio)
{
    if (gpio == pins::kUnusedPin) {
        return;
    }
    uint8_t* slots[] = {
        &map.red, &map.green, &map.rgb1R, &map.rgb1G,
        &map.rgb1B, &map.rgb2R, &map.rgb2G, &map.rgb2B,
    };
    const LedRole roles[] = {
        LedRole::Red, LedRole::Green, LedRole::Rgb1R, LedRole::Rgb1G,
        LedRole::Rgb1B, LedRole::Rgb2R, LedRole::Rgb2G, LedRole::Rgb2B,
    };
    for (size_t i = 0; i < 8; ++i) {
        if (roles[i] == self) {
            continue;
        }
        if (*slots[i] == gpio) {
            release_one(*slots[i]);
            *slots[i] = pins::kUnusedPin;
        }
    }
}

bool read_nvs(PinMap* out)
{
    if (!g_prefs.begin(kNvsNamespace, true)) {
        return false;
    }
    const size_t len = g_prefs.getBytesLength(kNvsPinsKey);
    if (len != sizeof(PinMap)) {
        g_prefs.end();
        return false;
    }
    const size_t got = g_prefs.getBytes(kNvsPinsKey, out, sizeof(PinMap));
    g_prefs.end();
    return got == sizeof(PinMap);
}

}  // namespace

void pin_map_begin()
{
    g_map = make_defaults();
    g_source = PinMapSource::Default;

    PinMap loaded{};
    if (read_nvs(&loaded) && all_allowed(loaded) && !has_duplicate(loaded)) {
        g_map = loaded;
        g_source = PinMapSource::Nvs;
    }

    claim_outputs(g_map);
}

const PinMap& pin_map_active()
{
    return g_map;
}

PinMapSource pin_map_source()
{
    return g_source;
}

uint8_t pin_map_get(LedRole role)
{
    uint8_t* ptr = pin_ptr(g_map, role);
    if (ptr == nullptr) {
        return g_map.red;
    }
    return *ptr;
}

PinMapResult pin_map_set(LedRole role, uint8_t gpio)
{
    uint8_t* ptr = pin_ptr(g_map, role);
    if (ptr == nullptr) {
        return PinMapResult::BadPin;
    }
    // 0 = unused (disable role). Else must be on allow-list.
    if (!pins::isMappedPin(gpio)) {
        return PinMapResult::BadPin;
    }
    if (*ptr == gpio) {
        return PinMapResult::Ok;
    }

    release_one(*ptr);
    steal_gpio(g_map, role, gpio);
    *ptr = gpio;
    claim_one(gpio);
    return PinMapResult::Ok;
}

PinMapResult pin_map_save()
{
    if (!g_prefs.begin(kNvsNamespace, false)) {
        return PinMapResult::NvsError;
    }
    const size_t wrote = g_prefs.putBytes(kNvsPinsKey, &g_map, sizeof(g_map));
    g_prefs.end();
    if (wrote != sizeof(g_map)) {
        return PinMapResult::NvsError;
    }
    g_source = PinMapSource::Nvs;
    return PinMapResult::Ok;
}

PinMapResult pin_map_load()
{
    PinMap loaded{};
    if (read_nvs(&loaded) && all_allowed(loaded) && !has_duplicate(loaded)) {
        release_outputs(g_map);
        g_map = loaded;
        g_source = PinMapSource::Nvs;
        claim_outputs(g_map);
        return PinMapResult::Ok;
    }

    release_outputs(g_map);
    g_map = make_defaults();
    g_source = PinMapSource::Default;
    claim_outputs(g_map);
    return PinMapResult::Ok;
}

PinMapResult pin_map_reset()
{
    if (!g_prefs.begin(kNvsNamespace, false)) {
        return PinMapResult::NvsError;
    }
    g_prefs.remove(kNvsPinsKey);
    g_prefs.end();

    release_outputs(g_map);
    g_map = make_defaults();
    g_source = PinMapSource::Default;
    claim_outputs(g_map);
    return PinMapResult::Ok;
}

}  // namespace runstate
