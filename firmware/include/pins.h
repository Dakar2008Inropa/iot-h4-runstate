#pragma once

// Default GPIO map + allow-list for output pins (MVP).

#include <stddef.h>
#include <stdint.h>

namespace runstate {
namespace pins {

constexpr uint8_t kUnusedPin = 0;  // role disabled — not a physical GPIO

constexpr uint8_t kDefaultRed = 26;
constexpr uint8_t kDefaultGreen = 25;
// RGB1 red die is dead — R unused. Blue is wired to D14 on the breadboard (not 32).
constexpr uint8_t kDefaultRgb1R = kUnusedPin;
constexpr uint8_t kDefaultRgb1G = 27;
constexpr uint8_t kDefaultRgb1B = 14;
constexpr uint8_t kDefaultRgb2R = 33;
constexpr uint8_t kDefaultRgb2G = 18;
constexpr uint8_t kDefaultRgb2B = 19;

// Allowed output GPIOs (excludes strapping, UART0, flash, input-only).
// GPIO 14 is free (was RGB1 R) — still allowed for remapping.
constexpr uint8_t kAllowedOutputs[] = {
    4, 13, 14, 16, 17, 18, 19, 21, 22, 23, 25, 26, 27, 32, 33,
};

constexpr size_t kAllowedOutputCount =
    sizeof(kAllowedOutputs) / sizeof(kAllowedOutputs[0]);

inline bool isAllowedOutput(uint8_t gpio)
{
    for (size_t i = 0; i < kAllowedOutputCount; ++i) {
        if (kAllowedOutputs[i] == gpio) {
            return true;
        }
    }
    return false;
}

// Mapped pin: unused (0) or on the allow-list.
inline bool isMappedPin(uint8_t gpio)
{
    return gpio == kUnusedPin || isAllowedOutput(gpio);
}

}  // namespace pins
}  // namespace runstate
