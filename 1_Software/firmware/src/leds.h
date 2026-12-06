#ifndef LEDS_H
#define LEDS_H

#include <stdint.h>

#include "protocol.h"

void Leds_Init(void);

/* rgb: LED_COUNT троек R, G, B; brightness 0..255. Применяется в Leds_Update. */
void Leds_Set(const uint8_t* rgb, uint8_t brightness);
void Leds_SetAll(uint8_t value);
void Leds_Off(void);

/* Отправить кадр на WS2812, только если цвет изменился. */
void Leds_Update(void);

#endif
