/*
 * USB CPU-RAM — прошивка стрелочных индикаторов загрузки CPU и RAM.
 *
 * ATmega16U2 @ 16 МГц, LUFA, vendor-defined HID (без драйвера и без COM-порта).
 * Протокол описан в include/protocol.h.
 */
#include <avr/interrupt.h>
#include <avr/power.h>
#include <avr/wdt.h>
#include <string.h>

#include <LUFA/Drivers/USB/USB.h>

#include "bootloader.h"
#include "config.h"
#include "descriptors.h"
#include "gauges.h"
#include "leds.h"
#include "protocol.h"
#include "settings.h"

/* Системный тик: Timer1 переполняется 16 МГц / 8 / 256 = 7812.5 раз в секунду,
   каждые 78 переполнений ~ 10 мс. Счётчик 8-битный, читается атомарно. */
#define OVERFLOWS_PER_TICK  78
#define TICKS_PER_SECOND    100

static volatile uint8_t TickCount;

/* Ответ, ожидающий отправки в IN-отчёте. */
static uint8_t PendingReport[REPORT_SIZE];
static bool    ReportPending;

/* Сколько тиков прошло с последней команды CMD_SET_STATE. */
static uint16_t TicksSinceData;
static bool     Connected;

/* Стартовый тест: стрелки и подсветка плавно проходят шкалу вверх и вниз. */
static uint8_t SelfTestStep;
#define SELF_TEST_STEPS     120

static bool    BootloaderRequested;
static uint8_t BootloaderDelay;

ISR(TIMER1_OVF_vect)
{
	static uint8_t overflows;

	if (++overflows >= OVERFLOWS_PER_TICK)
	{
		overflows = 0;
		TickCount++;
	}
}

static void SetupHardware(void)
{
	MCUSR &= ~(1 << WDRF);
	wdt_disable();
	clock_prescale_set(clock_div_1);

	Settings_Load();
	Gauges_Init();
	Leds_Init();

	TIMSK1 = (1 << TOIE1);

	USB_Init();
}

static void QueueReport(const uint8_t* report)
{
	memcpy(PendingReport, report, REPORT_SIZE);
	ReportPending = true;
}

static void FillInfo(uint8_t* report)
{
	memset(report, 0, REPORT_SIZE);
	report[0] = CMD_GET_INFO;
	report[1] = PROTOCOL_VERSION;
	report[2] = FW_VERSION_MAJOR;
	report[3] = FW_VERSION_MINOR;
	report[4] = (Bootloader_IsAvailable() ? FLAG_BOOTLOADER_JUMP : 0) |
	            (Settings_IsSaved()       ? FLAG_SETTINGS_SAVED  : 0);
	report[5] = Settings.smoothing;
	report[6] = Settings.timeoutSeconds;
}

static void Park(void)
{
	Gauges_SetTarget(GAUGE_CPU, 0);
	Gauges_SetTarget(GAUGE_RAM, 0);
	Leds_Off();
}

static void ProcessCommand(const uint8_t* data)
{
	uint8_t reply[REPORT_SIZE];
	memset(reply, 0, sizeof(reply));

	switch (data[0])
	{
		case CMD_SET_STATE:
			TicksSinceData = 0;
			Connected      = true;
			if (SelfTestStep < SELF_TEST_STEPS)
				break;
			Gauges_SetTarget(GAUGE_CPU, data[1]);
			Gauges_SetTarget(GAUGE_RAM, data[2]);
			Leds_Set(&data[4], data[3]);
			break;

		case CMD_GET_INFO:
			FillInfo(reply);
			QueueReport(reply);
			break;

		case CMD_SET_CONFIG:
			if (data[1] <= 3)
				Settings.smoothing = data[1];
			if (data[2] >= 1 && data[2] <= 60)
				Settings.timeoutSeconds = data[2];
			break;

		case CMD_SET_CAL:
			if (data[1] < GAUGE_COUNT)
				memcpy(Settings.calibration[data[1]], &data[2], CAL_POINTS);
			break;

		case CMD_GET_CAL:
			if (data[1] < GAUGE_COUNT)
			{
				reply[0] = CMD_GET_CAL;
				reply[1] = data[1];
				memcpy(&reply[2], Settings.calibration[data[1]], CAL_POINTS);
				QueueReport(reply);
			}
			break;

		case CMD_SAVE:
			Settings_Save();
			reply[0] = CMD_SAVE;
			reply[1] = 1;
			QueueReport(reply);
			break;

		case CMD_RESET_CAL:
			Settings_ResetCalibration();
			break;

		case CMD_PARK:
			Connected = false;
			Park();
			break;

		case CMD_ENTER_BOOTLOADER:
			if (data[1] == 'B' && data[2] == 'O' && data[3] == 'O' && data[4] == 'T')
			{
				if (Bootloader_IsAvailable())
				{
					/* Даём хосту завершить текущую передачу, затем уходим в загрузчик. */
					BootloaderRequested = true;
					BootloaderDelay     = 5;
				}
				else
				{
					reply[0] = CMD_ENTER_BOOTLOADER;
					reply[1] = 0;
					QueueReport(reply);
				}
			}
			break;
	}
}

static void HID_Task(void)
{
	if (USB_DeviceState != DEVICE_STATE_Configured)
		return;

	Endpoint_SelectEndpoint(HID_OUT_EPADDR);

	if (Endpoint_IsOUTReceived())
	{
		if (Endpoint_IsReadWriteAllowed())
		{
			uint8_t data[REPORT_SIZE];
			memset(data, 0, sizeof(data));
			Endpoint_Read_Stream_LE(data, sizeof(data), NULL);
			ProcessCommand(data);
		}

		Endpoint_ClearOUT();
	}

	if (ReportPending)
	{
		Endpoint_SelectEndpoint(HID_IN_EPADDR);

		if (Endpoint_IsINReady())
		{
			Endpoint_Write_Stream_LE(PendingReport, REPORT_SIZE, NULL);
			Endpoint_ClearIN();
			ReportPending = false;
		}
	}
}

static void Tick(void)
{
	if (SelfTestStep < SELF_TEST_STEPS)
	{
		/* Треугольник 0 -> 255 -> 0 за 1.2 с. */
		uint8_t  half  = SELF_TEST_STEPS / 2;
		uint16_t phase = (SelfTestStep < half) ? SelfTestStep : (SELF_TEST_STEPS - 1 - SelfTestStep);
		uint8_t  value = (uint8_t)(phase * 255U / (half - 1));

		Gauges_SetTarget(GAUGE_CPU, value);
		Gauges_SetTarget(GAUGE_RAM, value);
		Leds_SetAll(value / 4);

		if (++SelfTestStep == SELF_TEST_STEPS)
			Park();
	}
	else if (Connected && ++TicksSinceData >= (uint16_t)Settings.timeoutSeconds * TICKS_PER_SECOND)
	{
		/* Программа на ПК закрыта или ПК уснул: плавно в ноль. */
		Connected = false;
		Park();
	}

	Gauges_Update();
	Leds_Update();

	if (BootloaderRequested && --BootloaderDelay == 0)
		Bootloader_Enter();
}

int main(void)
{
	SetupHardware();
	wdt_enable(WDTO_2S);
	GlobalInterruptEnable();

	uint8_t lastTick = TickCount;

	for (;;)
	{
		wdt_reset();

		HID_Task();
		USB_USBTask();

		uint8_t now = TickCount;
		while (lastTick != now)
		{
			lastTick++;
			Tick();
		}
	}
}

/* ---------------------------- События USB ---------------------------- */

void EVENT_USB_Device_ConfigurationChanged(void)
{
	Endpoint_ConfigureEndpoint(HID_IN_EPADDR,  EP_TYPE_INTERRUPT, HID_EPSIZE, 1);
	Endpoint_ConfigureEndpoint(HID_OUT_EPADDR, EP_TYPE_INTERRUPT, HID_EPSIZE, 1);
}

/* Запросы класса HID по управляющему каналу. Нужны для HidD_SetOutputReport /
   HidD_GetInputReport в Windows, hidraw в Linux и WebHID. */
void EVENT_USB_Device_ControlRequest(void)
{
	if ((USB_ControlRequest.bmRequestType & (CONTROL_REQTYPE_TYPE | CONTROL_REQTYPE_RECIPIENT)) !=
	    (REQTYPE_CLASS | REQREC_INTERFACE))
	{
		return;
	}

	switch (USB_ControlRequest.bRequest)
	{
		case HID_REQ_GetReport:
			if (USB_ControlRequest.bmRequestType == (REQDIR_DEVICETOHOST | REQTYPE_CLASS | REQREC_INTERFACE))
			{
				uint8_t report[REPORT_SIZE];
				FillInfo(report);

				Endpoint_ClearSETUP();
				Endpoint_Write_Control_Stream_LE(report, sizeof(report));
				Endpoint_ClearOUT();
			}
			break;

		case HID_REQ_SetReport:
			if (USB_ControlRequest.bmRequestType == (REQDIR_HOSTTODEVICE | REQTYPE_CLASS | REQREC_INTERFACE))
			{
				uint8_t report[REPORT_SIZE];
				memset(report, 0, sizeof(report));
				uint16_t length = USB_ControlRequest.wLength;
				if (length > sizeof(report))
					length = sizeof(report);

				Endpoint_ClearSETUP();
				Endpoint_Read_Control_Stream_LE(report, length);
				Endpoint_ClearIN();

				ProcessCommand(report);
			}
			break;

		case HID_REQ_SetIdle:
			if (USB_ControlRequest.bmRequestType == (REQDIR_HOSTTODEVICE | REQTYPE_CLASS | REQREC_INTERFACE))
			{
				Endpoint_ClearSETUP();
				Endpoint_ClearStatusStage();
			}
			break;
	}
}
