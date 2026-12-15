#pragma once

// Active GPIO map: NVS when present, else pins.h defaults.

#include <stdint.h>

#include "command_parser.h"

namespace runstate {

struct PinMap {
    uint8_t red;
    uint8_t green;
    uint8_t rgb1R;
    uint8_t rgb1G;
    uint8_t rgb1B;
    uint8_t rgb2R;
    uint8_t rgb2G;
    uint8_t rgb2B;
};

enum class PinMapSource : uint8_t {
    Default = 0,
    Nvs,
};

enum class PinMapResult : uint8_t {
    Ok = 0,
    BadPin,
    PinInUse,
    NvsError,
};

constexpr char kNvsNamespace[] = "runstate";
constexpr char kNvsPinsKey[] = "pins";

void pin_map_begin();
const PinMap& pin_map_active();
PinMapSource pin_map_source();
uint8_t pin_map_get(LedRole role);
PinMapResult pin_map_set(LedRole role, uint8_t gpio);
PinMapResult pin_map_save();
PinMapResult pin_map_load();
PinMapResult pin_map_reset();

}  // namespace runstate
