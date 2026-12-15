#include "light_map.h"

#include <stdio.h>
#include <string.h>

#include "protocol.h"

namespace runstate {
namespace {

bool hex_nibble(char c, uint8_t* out)
{
    if (c >= '0' && c <= '9') {
        *out = static_cast<uint8_t>(c - '0');
        return true;
    }
    if (c >= 'A' && c <= 'F') {
        *out = static_cast<uint8_t>(10 + (c - 'A'));
        return true;
    }
    if (c >= 'a' && c <= 'f') {
        *out = static_cast<uint8_t>(10 + (c - 'a'));
        return true;
    }
    return false;
}

bool parse_hex_byte(const char* p, uint8_t* out)
{
    uint8_t hi = 0;
    uint8_t lo = 0;
    if (!hex_nibble(p[0], &hi) || !hex_nibble(p[1], &lo)) {
        return false;
    }
    *out = static_cast<uint8_t>((hi << 4) | lo);
    return true;
}

bool named_color(const char* token, Rgb8* out)
{
    // Presets — full 24-bit; PWM drives the mix on the LED.
    if (strcmp(token, protocol::kColorRed) == 0) {
        *out = Rgb8{255, 0, 0};
        return true;
    }
    if (strcmp(token, protocol::kColorGreen) == 0) {
        *out = Rgb8{0, 255, 0};
        return true;
    }
    if (strcmp(token, protocol::kColorBlue) == 0) {
        *out = Rgb8{0, 0, 255};
        return true;
    }
    if (strcmp(token, protocol::kColorYellow) == 0) {
        *out = Rgb8{255, 220, 0};
        return true;
    }
    if (strcmp(token, protocol::kColorOrange) == 0) {
        *out = Rgb8{255, 120, 0};
        return true;
    }
    if (strcmp(token, protocol::kColorCyan) == 0) {
        *out = Rgb8{0, 220, 255};
        return true;
    }
    if (strcmp(token, protocol::kColorMagenta) == 0
        || strcmp(token, protocol::kColorPurple) == 0) {
        *out = Rgb8{200, 0, 255};
        return true;
    }
    if (strcmp(token, protocol::kColorPink) == 0) {
        *out = Rgb8{255, 80, 160};
        return true;
    }
    if (strcmp(token, protocol::kColorWhite) == 0) {
        *out = Rgb8{255, 255, 255};
        return true;
    }
    return false;
}

}  // namespace

bool parse_rgb8(const char* token, Rgb8* out)
{
    if (token == nullptr || out == nullptr) {
        return false;
    }
    if (named_color(token, out)) {
        return true;
    }
    if (strlen(token) != 6) {
        return false;
    }
    return parse_hex_byte(token, &out->r)
        && parse_hex_byte(token + 2, &out->g)
        && parse_hex_byte(token + 4, &out->b);
}

void format_rgb8(Rgb8 color, char out[7])
{
    snprintf(out, 7, "%02X%02X%02X", color.r, color.g, color.b);
}

const char* light_mode_token(LightMode mode)
{
    return mode == LightMode::Sync ? protocol::kModeSync : protocol::kModeSeq;
}

}  // namespace runstate
