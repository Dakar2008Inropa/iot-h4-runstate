#include "blink_timer.h"

#include <Arduino.h>

#include "config.h"

namespace runstate {
namespace {

// Timer group 0, timer 0 — ISR only sets a flag (see ESP32 TRM timer config bits).
// Arduino-ESP32 3.x: timerBegin(frequencyHz) maps to divider/alarm setup under the hood.
hw_timer_t* g_timer = nullptr;
volatile bool g_tickPending = false;

void IRAM_ATTR on_timer_tick()
{
    g_tickPending = true;
}

}  // namespace

void blink_timer_begin()
{
    g_tickPending = false;

    // 1 MHz base clock → alarm every kTickIntervalMs milliseconds.
    constexpr uint32_t kTimerHz = 1000000;
    const uint64_t alarmTicks =
        static_cast<uint64_t>(config::kTickIntervalMs) * (kTimerHz / 1000u);

    g_timer = timerBegin(kTimerHz);
    timerAttachInterrupt(g_timer, &on_timer_tick);
    timerAlarm(g_timer, alarmTicks, true, 0);
}

bool blink_timer_take_tick()
{
    if (!g_tickPending) {
        return false;
    }
    g_tickPending = false;
    return true;
}

}  // namespace runstate
