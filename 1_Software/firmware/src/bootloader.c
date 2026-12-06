/*
 * Программный вход в загрузчик LUFA CDC.
 *
 * При фьюзе BOOTRST загрузчик сам решает при старте, оставаться ли в нём:
 * остаётся он только после внешнего сброса (кнопка), а флаг EXTRF программно
 * установить нельзя. Поэтому прыгать на начало загрузчика (0x3000) бесполезно:
 * он тут же вернёт управление прошивке.
 *
 * Вместо этого прошивка повторяет то, что загрузчик делает в самом начале
 * (r1 = 0, SREG = 0, указатель стека на конец ОЗУ), и переходит сразу за его
 * проверкой, на копирование .data. Это место находится поиском характерной
 * последовательности инструкций в первых 512 байтах загрузчика, так что
 * подходит для любой сборки LUFA CDC-загрузчика под ATmega16U2/32U2, а не
 * только для одного конкретного hex-файла.
 */
#include "bootloader.h"
#include "config.h"
#include "gauges.h"
#include "leds.h"

#include <avr/interrupt.h>
#include <avr/pgmspace.h>
#include <avr/wdt.h>
#include <util/delay.h>

#include <LUFA/Drivers/USB/USB.h>

/* ldi r17, hi8(__data_end); ldi r26, lo8(__data_start); ldi r27, hi8(__data_start)
   (__data_start = 0x0100 у ATmega16U2) — начало __do_copy_data в avr-libc. */
static const uint8_t DataCopyPattern[] PROGMEM = {0x11, 0xE0, 0xA0, 0xE0, 0xB1, 0xE0};

static uint16_t FindEntry(void)
{
	for (uint16_t address = BOOTLOADER_START; address < BOOTLOADER_START + BOOTLOADER_SCAN_LENGTH; address += 2)
	{
		uint8_t matched = 0;
		while (matched < sizeof(DataCopyPattern) &&
		       pgm_read_byte(address + matched) == pgm_read_byte(&DataCopyPattern[matched]))
		{
			matched++;
		}

		if (matched == sizeof(DataCopyPattern))
			return address;
	}

	return 0;
}

bool Bootloader_IsAvailable(void)
{
	return FindEntry() != 0;
}

__attribute__((noinline)) void Bootloader_Enter(void)
{
	uint16_t entry = FindEntry();
	if (!entry)
		return;

	/* Плавность здесь не нужна: стрелки и подсветку гасим сразу. */
	Leds_Off();
	Leds_Update();

	cli();
	wdt_disable();
	Gauges_Off();

	/* Отключиться от шины, чтобы ПК увидел отсоединение HID-устройства. */
	USB_Disable();
	_delay_ms(250);

	uint16_t wordAddress = entry / 2;

	__asm__ __volatile__(
		"clr  r1                \n\t"
		"out  __SREG__, r1      \n\t"
		"ldi  r26, lo8(%[ramend]) \n\t"
		"ldi  r27, hi8(%[ramend]) \n\t"
		"out  __SP_H__, r27     \n\t"
		"out  __SP_L__, r26     \n\t"
		"movw r30, %[target]    \n\t"
		"ijmp                   \n\t"
		:
		: [target] "r" (wordAddress), [ramend] "i" (RAMEND)
		: "r26", "r27", "r30", "r31", "memory");

	for (;;);
}
