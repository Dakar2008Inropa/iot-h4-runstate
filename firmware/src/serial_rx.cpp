#include "serial_rx.h"

#include <Arduino.h>

#include "ringbuffer.h"

namespace runstate {
namespace {

void on_uart_receive()
{
    // Keep this short: only move bytes into the ring buffer.
    while (Serial.available() > 0) {
        const int value = Serial.read();
        if (value < 0) {
            break;
        }
        (void)ringbuffer_push(static_cast<uint8_t>(value));
    }
}

}  // namespace

void serial_rx_begin()
{
    ringbuffer_clear();
    Serial.onReceive(on_uart_receive);
}

}  // namespace runstate
