#pragma once

// RunState firmware constants — no magic numbers in .cpp files.

#include <stdint.h>

namespace runstate {
namespace config {

constexpr uint32_t kBaudRate = 115200;
// Base ISR tick — LED phase advances every runMs/failMs (from light_map).
constexpr uint32_t kTickIntervalMs = 50;
constexpr uint16_t kMaxLineLength = 40;
constexpr uint16_t kRingBufferSize = 128;
constexpr uint16_t kReadyDelayMs = 200;

// Blink period defaults / clamps (ms per half-cycle: on↔off or RGB1↔RGB2).
constexpr uint16_t kDefaultRunMs = 800;
constexpr uint16_t kDefaultFailMs = 700;
constexpr uint16_t kMinPeriodMs = 100;
constexpr uint16_t kMaxPeriodMs = 5000;

constexpr char kFirmwareVersion[] = "1.0";

#if defined(RUNSTATE_HW_STRIP)
constexpr char kHardwareTag[] = "STRIP";
#else
constexpr char kHardwareTag[] = "MVP";
#endif

}  // namespace config
}  // namespace runstate
