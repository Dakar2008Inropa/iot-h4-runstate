#pragma once

#include <stddef.h>
#include <stdint.h>

#include "config.h"

namespace runstate {

// Single-producer / single-consumer byte ring. Push may run from UART callback;
// pop runs from loop(). Critical sections protect indices on dual-core ESP32.

bool ringbuffer_push(uint8_t byte);
bool ringbuffer_pop(uint8_t* out);
void ringbuffer_clear();

}  // namespace runstate
