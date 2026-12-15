#include <string.h>
#include <unity.h>

#include "command_parser.h"
#include "config.h"

using runstate::Command;
using runstate::LedRole;
using runstate::LightSlot;
using runstate::parse_command_line;

static void assert_cmd(const char* line, Command expected)
{
    const auto p = parse_command_line(line);
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(expected), static_cast<uint8_t>(p.command));
}

void test_ping_idle_running_ok_fail(void)
{
    assert_cmd("PING", Command::Ping);
    assert_cmd("IDLE", Command::Idle);
    assert_cmd("RUNNING", Command::Running);
    assert_cmd("OK", Command::Ok);
    assert_cmd("FAIL", Command::Fail);
}

void test_test_red_and_off(void)
{
    auto p = parse_command_line("TEST RED");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(Command::Test), static_cast<uint8_t>(p.command));
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::Red), static_cast<uint8_t>(p.role));

    p = parse_command_line("TEST RGB1");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(Command::Test), static_cast<uint8_t>(p.command));
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::Rgb1), static_cast<uint8_t>(p.role));

    p = parse_command_line("TEST RGB2");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::Rgb2), static_cast<uint8_t>(p.role));

    assert_cmd("TEST OFF", Command::TestOff);
}

void test_test_bad_role(void)
{
    const auto p = parse_command_line("TEST PURPLE");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(Command::Test), static_cast<uint8_t>(p.command));
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::None), static_cast<uint8_t>(p.role));
}

void test_setpin_valid_and_unused(void)
{
    auto p = parse_command_line("SETPIN RED 26");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(Command::SetPin), static_cast<uint8_t>(p.command));
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::Red), static_cast<uint8_t>(p.role));
    TEST_ASSERT_TRUE(p.gpioOk);
    TEST_ASSERT_EQUAL_UINT8(26, p.gpio);

    p = parse_command_line("SETPIN RGB1_R 0");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::Rgb1R), static_cast<uint8_t>(p.role));
    TEST_ASSERT_TRUE(p.gpioOk);
    TEST_ASSERT_EQUAL_UINT8(0, p.gpio);
}

void test_setpin_bad_gpio_keeps_role(void)
{
    auto p = parse_command_line("SETPIN RED abc");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(Command::SetPin), static_cast<uint8_t>(p.command));
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::Red), static_cast<uint8_t>(p.role));
    TEST_ASSERT_FALSE(p.gpioOk);

    p = parse_command_line("SETPIN GREEN 300");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::Green), static_cast<uint8_t>(p.role));
    TEST_ASSERT_FALSE(p.gpioOk);
}

void test_setpin_bad_role(void)
{
    auto p = parse_command_line("SETPIN PURPLE 26");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(Command::SetPin), static_cast<uint8_t>(p.command));
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::None), static_cast<uint8_t>(p.role));

    p = parse_command_line("SETPIN RGB1 26");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LedRole::None), static_cast<uint8_t>(p.role));

    assert_cmd("SETPIN RED", Command::Unknown);
}

void test_unknown_command(void)
{
    assert_cmd("NOPE", Command::Unknown);
}

void test_too_long_line(void)
{
    char line[runstate::config::kMaxLineLength + 2];
    memset(line, 'A', sizeof(line) - 1);
    line[sizeof(line) - 1] = '\0';
    assert_cmd(line, Command::TooLong);
}

void test_empty_line(void)
{
    assert_cmd("", Command::None);
    assert_cmd(nullptr, Command::None);
}

void test_setlight_hex_and_named(void)
{
    auto p = parse_command_line("SETLIGHT RGB1 FF7800");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(Command::SetLight), static_cast<uint8_t>(p.command));
    TEST_ASSERT_TRUE(p.colorOk);
    TEST_ASSERT_EQUAL_UINT8(0xFF, p.color.r);
    TEST_ASSERT_EQUAL_UINT8(0x78, p.color.g);
    TEST_ASSERT_EQUAL_UINT8(0x00, p.color.b);

    p = parse_command_line("SETLIGHT RGB2 ORANGE");
    TEST_ASSERT_TRUE(p.colorOk);
    TEST_ASSERT_EQUAL_UINT8(255, p.color.r);

    p = parse_command_line("SETLIGHT MODE SYNC");
    TEST_ASSERT_TRUE(p.modeOk);
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(runstate::LightMode::Sync), static_cast<uint8_t>(p.mode));

    p = parse_command_line("SETLIGHT MIDDLE STRIP");
    TEST_ASSERT_TRUE(p.middleOk);
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(runstate::MiddleKind::Strip), static_cast<uint8_t>(p.middle));

    p = parse_command_line("SETLIGHT MIDDLE RGB");
    TEST_ASSERT_TRUE(p.middleOk);
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(runstate::MiddleKind::Rgb), static_cast<uint8_t>(p.middle));

    p = parse_command_line("SETLIGHT RUNMS 800");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LightSlot::RunMs), static_cast<uint8_t>(p.lightSlot));
    TEST_ASSERT_TRUE(p.periodOk);
    TEST_ASSERT_EQUAL_UINT16(800, p.periodMs);

    p = parse_command_line("SETLIGHT FAILMS 700");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LightSlot::FailMs), static_cast<uint8_t>(p.lightSlot));
    TEST_ASSERT_TRUE(p.periodOk);
    TEST_ASSERT_EQUAL_UINT16(700, p.periodMs);

    p = parse_command_line("SETLIGHT REDPWM 64");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LightSlot::RedPwm), static_cast<uint8_t>(p.lightSlot));
    TEST_ASSERT_TRUE(p.dutyOk);
    TEST_ASSERT_EQUAL_UINT8(64, p.duty);

    p = parse_command_line("SETLIGHT GREENPWM 200");
    TEST_ASSERT_EQUAL_UINT8(static_cast<uint8_t>(LightSlot::GreenPwm), static_cast<uint8_t>(p.lightSlot));
    TEST_ASSERT_TRUE(p.dutyOk);
    TEST_ASSERT_EQUAL_UINT8(200, p.duty);

    assert_cmd("GETLIGHT", Command::GetLight);
}

void setUp(void) {}
void tearDown(void) {}

int main(int argc, char** argv)
{
    (void)argc;
    (void)argv;
    UNITY_BEGIN();
    RUN_TEST(test_ping_idle_running_ok_fail);
    RUN_TEST(test_test_red_and_off);
    RUN_TEST(test_test_bad_role);
    RUN_TEST(test_setpin_valid_and_unused);
    RUN_TEST(test_setpin_bad_gpio_keeps_role);
    RUN_TEST(test_setpin_bad_role);
    RUN_TEST(test_unknown_command);
    RUN_TEST(test_too_long_line);
    RUN_TEST(test_empty_line);
    RUN_TEST(test_setlight_hex_and_named);
    return UNITY_END();
}
