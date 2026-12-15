#pragma once

// Serial command and reply tokens (ASCII protocol v1).

namespace runstate {
namespace protocol {

constexpr char kCmdPing[] = "PING";
constexpr char kCmdIdle[] = "IDLE";
constexpr char kCmdRunning[] = "RUNNING";
constexpr char kCmdOk[] = "OK";
constexpr char kCmdFail[] = "FAIL";
constexpr char kCmdTest[] = "TEST";
constexpr char kCmdTestOff[] = "OFF";
constexpr char kCmdGetPins[] = "GETPINS";
constexpr char kCmdSetPin[] = "SETPIN";
constexpr char kCmdSavePins[] = "SAVEPINS";
constexpr char kCmdLoadPins[] = "LOADPINS";
constexpr char kCmdResetPins[] = "RESETPINS";
constexpr char kCmdGetLight[] = "GETLIGHT";
constexpr char kCmdSetLight[] = "SETLIGHT";
constexpr char kCmdSaveLight[] = "SAVELIGHT";
constexpr char kCmdLoadLight[] = "LOADLIGHT";
constexpr char kCmdResetLight[] = "RESETLIGHT";

constexpr char kLight[] = "LIGHT";
constexpr char kLightRgb1[] = "RGB1";
constexpr char kLightRgb2[] = "RGB2";
constexpr char kLightMode[] = "MODE";
constexpr char kLightMiddle[] = "MIDDLE";
constexpr char kLightRunMs[] = "RUNMS";
constexpr char kLightFailMs[] = "FAILMS";
constexpr char kLightRedPwm[] = "REDPWM";
constexpr char kLightGreenPwm[] = "GREENPWM";
constexpr char kModeSeq[] = "SEQ";
constexpr char kModeSync[] = "SYNC";
constexpr char kMiddleRgb[] = "RGB";
constexpr char kMiddleStrip[] = "STRIP";

constexpr char kColorRed[] = "RED";
constexpr char kColorGreen[] = "GREEN";
constexpr char kColorBlue[] = "BLUE";
constexpr char kColorYellow[] = "YELLOW";
constexpr char kColorOrange[] = "ORANGE";
constexpr char kColorCyan[] = "CYAN";
constexpr char kColorMagenta[] = "MAGENTA";
constexpr char kColorPurple[] = "PURPLE";
constexpr char kColorPink[] = "PINK";
constexpr char kColorWhite[] = "WHITE";

constexpr char kRoleRed[] = "RED";
constexpr char kRoleGreen[] = "GREEN";
constexpr char kRoleRgb1R[] = "RGB1_R";
constexpr char kRoleRgb1G[] = "RGB1_G";
constexpr char kRoleRgb1B[] = "RGB1_B";
constexpr char kRoleRgb2R[] = "RGB2_R";
constexpr char kRoleRgb2G[] = "RGB2_G";
constexpr char kRoleRgb2B[] = "RGB2_B";

constexpr char kAck[] = "ACK";
constexpr char kErr[] = "ERR";
constexpr char kPong[] = "PONG";
constexpr char kReady[] = "READY";
constexpr char kPins[] = "PINS";
constexpr char kFromNvs[] = "NVS";
constexpr char kFromDefault[] = "DEFAULT";

constexpr char kErrUnknown[] = "UNKNOWN_COMMAND";
constexpr char kErrTooLong[] = "TOO_LONG";
constexpr char kErrBusy[] = "BUSY";
constexpr char kErrBadRole[] = "BAD_ROLE";
constexpr char kErrBadPin[] = "BAD_PIN";
constexpr char kErrPinInUse[] = "PIN_IN_USE";
constexpr char kErrNvs[] = "NVS";
constexpr char kErrBadColor[] = "BAD_COLOR";
constexpr char kErrBadMode[] = "BAD_MODE";
constexpr char kErrBadMiddle[] = "BAD_MIDDLE";
constexpr char kErrBadPeriod[] = "BAD_PERIOD";
constexpr char kErrBadDuty[] = "BAD_DUTY";

}  // namespace protocol
}  // namespace runstate
