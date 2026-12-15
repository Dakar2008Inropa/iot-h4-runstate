#pragma once

namespace runstate {

// Hardware timer ISR sets a tick flag; loop consumes it via blink_timer_take_tick().

void blink_timer_begin();
bool blink_timer_take_tick();

}  // namespace runstate
