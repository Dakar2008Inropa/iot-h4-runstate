#pragma once

namespace runstate {

// Hooks UART RX into the ring buffer (Serial.onReceive → push).

void serial_rx_begin();

}  // namespace runstate
