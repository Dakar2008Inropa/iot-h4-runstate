#pragma once

#include <stdint.h>

namespace runstate {

enum class DeviceState : uint8_t {
    Idle = 0,
    Running,
    Ok,
    Fail,
};

void state_machine_begin();
DeviceState state_machine_state();
void state_machine_set(DeviceState next);
const char* state_machine_name(DeviceState state);

}  // namespace runstate
