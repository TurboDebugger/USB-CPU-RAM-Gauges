#include "leds.h"
#include "light_ws2812.h"

#include <stdbool.h>
#include <string.h>

/* Буфер в порядке WS2812: G, R, B. */
static uint8_t Frame[LED_COUNT * 3];
static bool    Dirty = true;

void Leds_Init(void)
{
	Leds_Off();
}

static void Leds_Store(uint8_t index, uint8_t value)
{
	if (Frame[index] != value)
	{
		Frame[index] = value;
		Dirty = true;
	}
}

void Leds_Set(const uint8_t* rgb, uint8_t brightness)
{
	for (uint8_t led = 0; led < LED_COUNT; led++)
	{
		const uint8_t* color = &rgb[led * 3];

		/* Целочисленное масштабирование вместо double: (c * (b + 1)) / 256. */
		Leds_Store(led * 3 + 0, (uint8_t)(((uint16_t)color[1] * (brightness + 1)) >> 8));
		Leds_Store(led * 3 + 1, (uint8_t)(((uint16_t)color[0] * (brightness + 1)) >> 8));
		Leds_Store(led * 3 + 2, (uint8_t)(((uint16_t)color[2] * (brightness + 1)) >> 8));
	}
}

void Leds_SetAll(uint8_t value)
{
	for (uint8_t i = 0; i < sizeof(Frame); i++)
		Leds_Store(i, value);
}

void Leds_Off(void)
{
	Leds_SetAll(0);
}

void Leds_Update(void)
{
	if (!Dirty)
		return;

	Dirty = false;
	ws2812_setleds(Frame, LED_COUNT);
}
