#include "ringbuffer.h"

#include <Arduino.h>

namespace runstate {
namespace {

uint8_t g_buffer[config::kRingBufferSize];
volatile size_t g_head = 0;
volatile size_t g_tail = 0;

portMUX_TYPE g_mux = portMUX_INITIALIZER_UNLOCKED;

size_t next_index(size_t index)
{
    return (index + 1u) % config::kRingBufferSize;
}

}  // namespace

bool ringbuffer_push(uint8_t byte)
{
    portENTER_CRITICAL(&g_mux);
    const size_t head = g_head;
    const size_t next = next_index(head);
    if (next == g_tail) {
        portEXIT_CRITICAL(&g_mux);
        return false;  // full — drop byte rather than block in callback
    }
    g_buffer[head] = byte;
    g_head = next;
    portEXIT_CRITICAL(&g_mux);
    return true;
}

bool ringbuffer_pop(uint8_t* out)
{
    if (out == nullptr) {
        return false;
    }

    portENTER_CRITICAL(&g_mux);
    if (g_tail == g_head) {
        portEXIT_CRITICAL(&g_mux);
        return false;
    }
    *out = g_buffer[g_tail];
    g_tail = next_index(g_tail);
    portEXIT_CRITICAL(&g_mux);
    return true;
}

void ringbuffer_clear()
{
    portENTER_CRITICAL(&g_mux);
    g_head = 0;
    g_tail = 0;
    portEXIT_CRITICAL(&g_mux);
}

}  // namespace runstate
