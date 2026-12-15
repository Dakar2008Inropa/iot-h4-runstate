// RunState firmware.
// setup()/loop() only wire modules; logic lives in small units.

#include <Arduino.h>
#include <stdio.h>

#include "blink_timer.h"
#include "command_parser.h"
#include "config.h"
#include "leds.h"
#include "light_map.h"
#include "pin_map.h"
#include "protocol.h"
#include "ringbuffer.h"
#include "serial_rx.h"
#include "state_machine.h"

namespace {

char g_line[runstate::config::kMaxLineLength + 1];
uint16_t g_lineLength = 0;
bool g_lineOverflow = false;

// Stable per-chip id (efuse MAC) — not the USB COM number.
void print_device_id()
{
    const uint64_t mac = ESP.getEfuseMac();
    char id[13];
    snprintf(id, sizeof(id), "%04X%08X",
             static_cast<unsigned>(mac >> 32),
             static_cast<unsigned>(mac));
    Serial.print(" ID=");
    Serial.print(id);
}

void reply_ready()
{
    Serial.print(runstate::protocol::kReady);
    Serial.print(" RunState/");
    Serial.print(runstate::config::kFirmwareVersion);
    Serial.print(" HW=");
    Serial.print(runstate::config::kHardwareTag);
    print_device_id();
    Serial.println();
}

void reply_ack(const char* token)
{
    Serial.print(runstate::protocol::kAck);
    Serial.print(' ');
    Serial.println(token);
}

void reply_err(const char* reason)
{
    Serial.print(runstate::protocol::kErr);
    Serial.print(' ');
    Serial.println(reason);
}

void reply_pong()
{
    Serial.print(runstate::protocol::kPong);
    Serial.print(" RunState/");
    Serial.print(runstate::config::kFirmwareVersion);
    Serial.print(" HW=");
    Serial.print(runstate::config::kHardwareTag);
    print_device_id();
    Serial.print(" STATE=");
    Serial.println(runstate::state_machine_name(runstate::state_machine_state()));
}

void reply_pins()
{
    const runstate::PinMap& map = runstate::pin_map_active();
    Serial.print(runstate::protocol::kPins);
    Serial.print(' ');
    Serial.print(runstate::protocol::kRoleRed);
    Serial.print('=');
    Serial.print(map.red);
    Serial.print(' ');
    Serial.print(runstate::protocol::kRoleGreen);
    Serial.print('=');
    Serial.print(map.green);
    Serial.print(' ');
    Serial.print(runstate::protocol::kRoleRgb1R);
    Serial.print('=');
    Serial.print(map.rgb1R);
    Serial.print(' ');
    Serial.print(runstate::protocol::kRoleRgb1G);
    Serial.print('=');
    Serial.print(map.rgb1G);
    Serial.print(' ');
    Serial.print(runstate::protocol::kRoleRgb1B);
    Serial.print('=');
    Serial.print(map.rgb1B);
    Serial.print(' ');
    Serial.print(runstate::protocol::kRoleRgb2R);
    Serial.print('=');
    Serial.print(map.rgb2R);
    Serial.print(' ');
    Serial.print(runstate::protocol::kRoleRgb2G);
    Serial.print('=');
    Serial.print(map.rgb2G);
    Serial.print(' ');
    Serial.print(runstate::protocol::kRoleRgb2B);
    Serial.print('=');
    Serial.print(map.rgb2B);
    Serial.print(" FROM=");
    if (runstate::pin_map_source() == runstate::PinMapSource::Nvs) {
        Serial.println(runstate::protocol::kFromNvs);
    } else {
        Serial.println(runstate::protocol::kFromDefault);
    }
}

void reply_pin_result(runstate::PinMapResult result, const char* ackToken)
{
    switch (result) {
    case runstate::PinMapResult::Ok:
        reply_ack(ackToken);
        break;
    case runstate::PinMapResult::BadPin:
        reply_err(runstate::protocol::kErrBadPin);
        break;
    case runstate::PinMapResult::PinInUse:
        reply_err(runstate::protocol::kErrPinInUse);
        break;
    case runstate::PinMapResult::NvsError:
        reply_err(runstate::protocol::kErrNvs);
        break;
    }
}

void reply_light()
{
    const runstate::LightConfig& cfg = runstate::light_map_active();
    char c1[7];
    char c2[7];
    runstate::format_rgb8(cfg.rgb1, c1);
    runstate::format_rgb8(cfg.rgb2, c2);
    Serial.print(runstate::protocol::kLight);
    Serial.print(' ');
    Serial.print(c1);
    Serial.print(' ');
    Serial.print(c2);
    Serial.print(' ');
    Serial.print(runstate::light_mode_token(cfg.mode));
    Serial.print(' ');
    Serial.print(runstate::protocol::kLightMiddle);
    Serial.print('=');
    Serial.print(runstate::middle_kind_token(runstate::light_map_middle()));
    Serial.print(' ');
    Serial.print(runstate::protocol::kLightRunMs);
    Serial.print('=');
    Serial.print(runstate::light_map_run_ms());
    Serial.print(' ');
    Serial.print(runstate::protocol::kLightFailMs);
    Serial.print('=');
    Serial.print(runstate::light_map_fail_ms());
    Serial.print(' ');
    Serial.print(runstate::protocol::kLightRedPwm);
    Serial.print('=');
    Serial.print(runstate::light_map_red_pwm());
    Serial.print(' ');
    Serial.print(runstate::protocol::kLightGreenPwm);
    Serial.print('=');
    Serial.print(runstate::light_map_green_pwm());
    Serial.print(" FROM=");
    if (runstate::light_map_source() == runstate::LightMapSource::Nvs) {
        Serial.println(runstate::protocol::kFromNvs);
    } else {
        Serial.println(runstate::protocol::kFromDefault);
    }
}

void reply_light_result(runstate::LightMapResult result, const char* ackToken)
{
    switch (result) {
    case runstate::LightMapResult::Ok:
        reply_ack(ackToken);
        break;
    case runstate::LightMapResult::BadColor:
        reply_err(runstate::protocol::kErrBadColor);
        break;
    case runstate::LightMapResult::BadMode:
        reply_err(runstate::protocol::kErrBadMode);
        break;
    case runstate::LightMapResult::BadMiddle:
        reply_err(runstate::protocol::kErrBadMiddle);
        break;
    case runstate::LightMapResult::BadPeriod:
        reply_err(runstate::protocol::kErrBadPeriod);
        break;
    case runstate::LightMapResult::BadDuty:
        reply_err(runstate::protocol::kErrBadDuty);
        break;
    case runstate::LightMapResult::NvsError:
        reply_err(runstate::protocol::kErrNvs);
        break;
    }
}

bool require_idle()
{
    if (runstate::state_machine_state() != runstate::DeviceState::Idle) {
        reply_err(runstate::protocol::kErrBusy);
        return false;
    }
    return true;
}

void apply_status(runstate::DeviceState next, const char* token)
{
    if (runstate::leds_in_test()) {
        runstate::leds_exit_test();
    }
    runstate::state_machine_set(next);
    runstate::leds_apply_state(next);
    reply_ack(token);
}

// Commands accepted in any state. Returns false for config commands (Idle-only).
bool handle_status_command(runstate::Command command)
{
    switch (command) {
    case runstate::Command::None:
        return true;

    case runstate::Command::TooLong:
        reply_err(runstate::protocol::kErrTooLong);
        return true;

    case runstate::Command::Unknown:
        reply_err(runstate::protocol::kErrUnknown);
        return true;

    case runstate::Command::Ping:
        reply_pong();
        return true;

    case runstate::Command::Idle:
        apply_status(runstate::DeviceState::Idle, runstate::protocol::kCmdIdle);
        return true;

    case runstate::Command::Running:
        apply_status(runstate::DeviceState::Running, runstate::protocol::kCmdRunning);
        return true;

    case runstate::Command::Ok:
        apply_status(runstate::DeviceState::Ok, runstate::protocol::kCmdOk);
        return true;

    case runstate::Command::Fail:
        apply_status(runstate::DeviceState::Fail, runstate::protocol::kCmdFail);
        return true;

    default:
        return false;
    }
}

void handle_config_command(const runstate::ParsedCommand& parsed)
{
    switch (parsed.command) {
    case runstate::Command::TestOff:
        runstate::leds_exit_test();
        reply_ack(runstate::protocol::kCmdTest);
        return;

    case runstate::Command::Test:
        if (parsed.role == runstate::LedRole::None) {
            reply_err(runstate::protocol::kErrBadRole);
            return;
        }
        runstate::leds_enter_test(parsed.role);
        reply_ack(runstate::protocol::kCmdTest);
        return;

    case runstate::Command::GetPins:
        reply_pins();
        return;

    case runstate::Command::SetPin:
        if (parsed.role == runstate::LedRole::None) {
            reply_err(runstate::protocol::kErrBadRole);
            return;
        }
        if (!parsed.gpioOk) {
            reply_err(runstate::protocol::kErrBadPin);
            return;
        }
        reply_pin_result(
            runstate::pin_map_set(parsed.role, parsed.gpio),
            runstate::protocol::kCmdSetPin);
        return;

    case runstate::Command::SavePins:
        reply_pin_result(runstate::pin_map_save(), runstate::protocol::kCmdSavePins);
        return;

    case runstate::Command::LoadPins:
        if (runstate::leds_in_test()) {
            runstate::leds_exit_test();
        }
        reply_pin_result(runstate::pin_map_load(), runstate::protocol::kCmdLoadPins);
        return;

    case runstate::Command::ResetPins:
        if (runstate::leds_in_test()) {
            runstate::leds_exit_test();
        }
        reply_pin_result(runstate::pin_map_reset(), runstate::protocol::kCmdResetPins);
        return;

    case runstate::Command::GetLight:
        reply_light();
        return;

    case runstate::Command::SetLight:
        if (parsed.lightSlot == runstate::LightSlot::Rgb1) {
            if (!parsed.colorOk) {
                reply_err(runstate::protocol::kErrBadColor);
                return;
            }
            reply_light_result(
                runstate::light_map_set_rgb1(parsed.color),
                runstate::protocol::kCmdSetLight);
            return;
        }
        if (parsed.lightSlot == runstate::LightSlot::Rgb2) {
            if (!parsed.colorOk) {
                reply_err(runstate::protocol::kErrBadColor);
                return;
            }
            reply_light_result(
                runstate::light_map_set_rgb2(parsed.color),
                runstate::protocol::kCmdSetLight);
            return;
        }
        if (parsed.lightSlot == runstate::LightSlot::Mode) {
            if (!parsed.modeOk) {
                reply_err(runstate::protocol::kErrBadMode);
                return;
            }
            reply_light_result(
                runstate::light_map_set_mode(parsed.mode),
                runstate::protocol::kCmdSetLight);
            return;
        }
        if (parsed.lightSlot == runstate::LightSlot::Middle) {
            if (!parsed.middleOk) {
                reply_err(runstate::protocol::kErrBadMiddle);
                return;
            }
            reply_light_result(
                runstate::light_map_set_middle(parsed.middle),
                runstate::protocol::kCmdSetLight);
            return;
        }
        if (parsed.lightSlot == runstate::LightSlot::RunMs) {
            if (!parsed.periodOk) {
                reply_err(runstate::protocol::kErrBadPeriod);
                return;
            }
            reply_light_result(
                runstate::light_map_set_run_ms(parsed.periodMs),
                runstate::protocol::kCmdSetLight);
            return;
        }
        if (parsed.lightSlot == runstate::LightSlot::FailMs) {
            if (!parsed.periodOk) {
                reply_err(runstate::protocol::kErrBadPeriod);
                return;
            }
            reply_light_result(
                runstate::light_map_set_fail_ms(parsed.periodMs),
                runstate::protocol::kCmdSetLight);
            return;
        }
        if (parsed.lightSlot == runstate::LightSlot::RedPwm) {
            if (!parsed.dutyOk) {
                reply_err(runstate::protocol::kErrBadDuty);
                return;
            }
            reply_light_result(
                runstate::light_map_set_red_pwm(parsed.duty),
                runstate::protocol::kCmdSetLight);
            return;
        }
        if (parsed.lightSlot == runstate::LightSlot::GreenPwm) {
            if (!parsed.dutyOk) {
                reply_err(runstate::protocol::kErrBadDuty);
                return;
            }
            reply_light_result(
                runstate::light_map_set_green_pwm(parsed.duty),
                runstate::protocol::kCmdSetLight);
            return;
        }
        reply_err(runstate::protocol::kErrUnknown);
        return;

    case runstate::Command::SaveLight:
        reply_light_result(runstate::light_map_save(), runstate::protocol::kCmdSaveLight);
        return;

    case runstate::Command::LoadLight:
        reply_light_result(runstate::light_map_load(), runstate::protocol::kCmdLoadLight);
        return;

    case runstate::Command::ResetLight:
        reply_light_result(runstate::light_map_reset(), runstate::protocol::kCmdResetLight);
        return;

    default:
        return;
    }
}

void handle_line(const char* line)
{
    const runstate::ParsedCommand parsed = runstate::parse_command_line(line);
    if (handle_status_command(parsed.command)) {
        return;
    }
    if (!require_idle()) {
        return;
    }
    handle_config_command(parsed);
}

void feed_byte(uint8_t byte)
{
    if (byte == '\r') {
        return;
    }

    if (byte == '\n') {
        if (g_lineOverflow) {
            reply_err(runstate::protocol::kErrTooLong);
        } else {
            g_line[g_lineLength] = '\0';
            handle_line(g_line);
        }
        g_lineLength = 0;
        g_lineOverflow = false;
        return;
    }

    if (g_lineOverflow) {
        return;
    }

    if (g_lineLength >= runstate::config::kMaxLineLength) {
        g_lineOverflow = true;
        return;
    }

    g_line[g_lineLength++] = static_cast<char>(byte);
}

}  // namespace

void setup()
{
    Serial.begin(runstate::config::kBaudRate);
    delay(runstate::config::kReadyDelayMs);

    runstate::serial_rx_begin();
    runstate::blink_timer_begin();
    runstate::state_machine_begin();
    runstate::pin_map_begin();
    runstate::light_map_begin();
    runstate::leds_begin();

    reply_ready();
}

void loop()
{
    uint8_t byte = 0;
    while (runstate::ringbuffer_pop(&byte)) {
        feed_byte(byte);
    }

    if (runstate::blink_timer_take_tick()) {
        runstate::leds_tick(runstate::state_machine_state());
    }
}
