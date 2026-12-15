#include "state_machine.h"

#include "protocol.h"

namespace runstate {
namespace {

DeviceState g_state = DeviceState::Idle;

}  // namespace

void state_machine_begin()
{
    g_state = DeviceState::Idle;
}

DeviceState state_machine_state()
{
    return g_state;
}

void state_machine_set(DeviceState next)
{
    // All transitions allowed — Bridge owns lock policy.
    g_state = next;
}

const char* state_machine_name(DeviceState state)
{
    switch (state) {
    case DeviceState::Idle:
        return protocol::kCmdIdle;
    case DeviceState::Running:
        return protocol::kCmdRunning;
    case DeviceState::Ok:
        return protocol::kCmdOk;
    case DeviceState::Fail:
        return protocol::kCmdFail;
    default:
        return protocol::kCmdIdle;
    }
}

}  // namespace runstate
