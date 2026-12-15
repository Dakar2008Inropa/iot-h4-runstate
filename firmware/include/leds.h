#pragma once

#include "command_parser.h"
#include "state_machine.h"

namespace runstate {

void leds_begin();
void leds_apply_state(DeviceState state);
void leds_tick(DeviceState state);
void leds_enter_test(LedRole role);
void leds_exit_test();
bool leds_in_test();

}  // namespace runstate
