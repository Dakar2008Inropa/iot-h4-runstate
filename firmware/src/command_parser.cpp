#include "command_parser.h"

#include <stdlib.h>
#include <string.h>

#include "config.h"
#include "protocol.h"

namespace runstate {
namespace {

bool equals(const char* a, const char* b)
{
    return strcmp(a, b) == 0;
}

LedRole parse_role(const char* token)
{
    if (equals(token, protocol::kRoleRed)) {
        return LedRole::Red;
    }
    if (equals(token, protocol::kRoleGreen)) {
        return LedRole::Green;
    }
    if (equals(token, protocol::kRoleRgb1R)) {
        return LedRole::Rgb1R;
    }
    if (equals(token, protocol::kRoleRgb1G)) {
        return LedRole::Rgb1G;
    }
    if (equals(token, protocol::kRoleRgb1B)) {
        return LedRole::Rgb1B;
    }
    if (equals(token, protocol::kRoleRgb2R)) {
        return LedRole::Rgb2R;
    }
    if (equals(token, protocol::kRoleRgb2G)) {
        return LedRole::Rgb2G;
    }
    if (equals(token, protocol::kRoleRgb2B)) {
        return LedRole::Rgb2B;
    }
    return LedRole::None;
}

bool parse_gpio(const char* token, uint8_t* out)
{
    if (token == nullptr || token[0] == '\0') {
        return false;
    }
    for (const char* p = token; *p != '\0'; ++p) {
        if (*p < '0' || *p > '9') {
            return false;
        }
    }
    const int value = atoi(token);
    if (value < 0 || value > 255) {
        return false;
    }
    *out = static_cast<uint8_t>(value);
    return true;
}

bool parse_u16(const char* token, uint16_t* out)
{
    if (token == nullptr || token[0] == '\0') {
        return false;
    }
    for (const char* p = token; *p != '\0'; ++p) {
        if (*p < '0' || *p > '9') {
            return false;
        }
    }
    const long value = atol(token);
    if (value < 0 || value > 65535) {
        return false;
    }
    *out = static_cast<uint16_t>(value);
    return true;
}

}  // namespace

ParsedCommand parse_command_line(const char* line)
{
    ParsedCommand parsed{};

    if (line == nullptr || line[0] == '\0') {
        return parsed;
    }

    if (strlen(line) > config::kMaxLineLength) {
        parsed.command = Command::TooLong;
        return parsed;
    }

    char buffer[config::kMaxLineLength + 1];
    strncpy(buffer, line, config::kMaxLineLength);
    buffer[config::kMaxLineLength] = '\0';

    char* save = nullptr;
    char* first = strtok_r(buffer, " \t", &save);
    if (first == nullptr) {
        return parsed;
    }

    if (equals(first, protocol::kCmdPing)) {
        parsed.command = Command::Ping;
        return parsed;
    }
    if (equals(first, protocol::kCmdIdle)) {
        parsed.command = Command::Idle;
        return parsed;
    }
    if (equals(first, protocol::kCmdRunning)) {
        parsed.command = Command::Running;
        return parsed;
    }
    if (equals(first, protocol::kCmdOk)) {
        parsed.command = Command::Ok;
        return parsed;
    }
    if (equals(first, protocol::kCmdFail)) {
        parsed.command = Command::Fail;
        return parsed;
    }
    if (equals(first, protocol::kCmdGetPins)) {
        parsed.command = Command::GetPins;
        return parsed;
    }
    if (equals(first, protocol::kCmdSavePins)) {
        parsed.command = Command::SavePins;
        return parsed;
    }
    if (equals(first, protocol::kCmdLoadPins)) {
        parsed.command = Command::LoadPins;
        return parsed;
    }
    if (equals(first, protocol::kCmdResetPins)) {
        parsed.command = Command::ResetPins;
        return parsed;
    }
    if (equals(first, protocol::kCmdGetLight)) {
        parsed.command = Command::GetLight;
        return parsed;
    }
    if (equals(first, protocol::kCmdSaveLight)) {
        parsed.command = Command::SaveLight;
        return parsed;
    }
    if (equals(first, protocol::kCmdLoadLight)) {
        parsed.command = Command::LoadLight;
        return parsed;
    }
    if (equals(first, protocol::kCmdResetLight)) {
        parsed.command = Command::ResetLight;
        return parsed;
    }
    if (equals(first, protocol::kCmdSetLight)) {
        char* slotToken = strtok_r(nullptr, " \t", &save);
        char* valueToken = strtok_r(nullptr, " \t", &save);
        if (slotToken == nullptr || valueToken == nullptr) {
            parsed.command = Command::Unknown;
            return parsed;
        }
        parsed.command = Command::SetLight;
        if (equals(slotToken, protocol::kLightRgb1)) {
            parsed.lightSlot = LightSlot::Rgb1;
            parsed.colorOk = parse_rgb8(valueToken, &parsed.color);
            return parsed;
        }
        if (equals(slotToken, protocol::kLightRgb2)) {
            parsed.lightSlot = LightSlot::Rgb2;
            parsed.colorOk = parse_rgb8(valueToken, &parsed.color);
            return parsed;
        }
        if (equals(slotToken, protocol::kLightMode)) {
            parsed.lightSlot = LightSlot::Mode;
            if (equals(valueToken, protocol::kModeSeq)) {
                parsed.mode = LightMode::Seq;
                parsed.modeOk = true;
            } else if (equals(valueToken, protocol::kModeSync)) {
                parsed.mode = LightMode::Sync;
                parsed.modeOk = true;
            }
            return parsed;
        }
        if (equals(slotToken, protocol::kLightMiddle)) {
            parsed.lightSlot = LightSlot::Middle;
            if (equals(valueToken, protocol::kMiddleRgb)) {
                parsed.middle = MiddleKind::Rgb;
                parsed.middleOk = true;
            } else if (equals(valueToken, protocol::kMiddleStrip)) {
                parsed.middle = MiddleKind::Strip;
                parsed.middleOk = true;
            }
            return parsed;
        }
        if (equals(slotToken, protocol::kLightRunMs)) {
            parsed.lightSlot = LightSlot::RunMs;
            parsed.periodOk = parse_u16(valueToken, &parsed.periodMs);
            return parsed;
        }
        if (equals(slotToken, protocol::kLightFailMs)) {
            parsed.lightSlot = LightSlot::FailMs;
            parsed.periodOk = parse_u16(valueToken, &parsed.periodMs);
            return parsed;
        }
        if (equals(slotToken, protocol::kLightRedPwm)) {
            parsed.lightSlot = LightSlot::RedPwm;
            parsed.dutyOk = parse_gpio(valueToken, &parsed.duty);
            return parsed;
        }
        if (equals(slotToken, protocol::kLightGreenPwm)) {
            parsed.lightSlot = LightSlot::GreenPwm;
            parsed.dutyOk = parse_gpio(valueToken, &parsed.duty);
            return parsed;
        }
        parsed.lightSlot = LightSlot::None;
        return parsed;
    }
    if (equals(first, protocol::kCmdSetPin)) {
        char* roleToken = strtok_r(nullptr, " \t", &save);
        char* gpioToken = strtok_r(nullptr, " \t", &save);
        if (roleToken == nullptr || gpioToken == nullptr) {
            parsed.command = Command::Unknown;
            return parsed;
        }
        parsed.command = Command::SetPin;
        parsed.role = parse_role(roleToken);
        if (parsed.role == LedRole::None) {
            return parsed;
        }
        // 0 = unused role. Allow-list is checked later by pin_map_set.
        parsed.gpioOk = parse_gpio(gpioToken, &parsed.gpio);
        return parsed;
    }
    if (equals(first, protocol::kCmdTest)) {
        char* second = strtok_r(nullptr, " \t", &save);
        if (second == nullptr) {
            parsed.command = Command::Unknown;
            return parsed;
        }
        if (equals(second, protocol::kCmdTestOff)) {
            parsed.command = Command::TestOff;
            return parsed;
        }
        parsed.command = Command::Test;
        // Composite RGB tests are TEST-only (not SETPIN roles).
        if (equals(second, protocol::kLightRgb1)) {
            parsed.role = LedRole::Rgb1;
            return parsed;
        }
        if (equals(second, protocol::kLightRgb2)) {
            parsed.role = LedRole::Rgb2;
            return parsed;
        }
        parsed.role = parse_role(second);
        return parsed;
    }

    parsed.command = Command::Unknown;
    return parsed;
}

const char* role_token(LedRole role)
{
    switch (role) {
    case LedRole::Red:
        return protocol::kRoleRed;
    case LedRole::Green:
        return protocol::kRoleGreen;
    case LedRole::Rgb1R:
        return protocol::kRoleRgb1R;
    case LedRole::Rgb1G:
        return protocol::kRoleRgb1G;
    case LedRole::Rgb1B:
        return protocol::kRoleRgb1B;
    case LedRole::Rgb2R:
        return protocol::kRoleRgb2R;
    case LedRole::Rgb2G:
        return protocol::kRoleRgb2G;
    case LedRole::Rgb2B:
        return protocol::kRoleRgb2B;
    case LedRole::Rgb1:
        return protocol::kLightRgb1;
    case LedRole::Rgb2:
        return protocol::kLightRgb2;
    default:
        return "";
    }
}

}  // namespace runstate
