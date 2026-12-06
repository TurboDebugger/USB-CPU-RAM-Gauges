#ifndef LIGHT_WS2812_H_
#define LIGHT_WS2812_H_

#include <avr/io.h>
#include <avr/interrupt.h>

#define WS2812_LEDNUM   4

#define ws2812_resettime  300

#define ws2812_port B     // Data port
#define ws2812_pin  7     // Data out pin (PB7)

void ws2812_setleds     (uint8_t  *ledarray, uint16_t number_of_leds);
void ws2812_setleds_pin (uint8_t  *ledarray, uint16_t number_of_leds,uint8_t pinmask);
void ws2812_sendarray     (uint8_t *array,uint16_t length);
void ws2812_sendarray_mask(uint8_t *array,uint16_t length, uint8_t pinmask);

/*
 * Internal defines
 */

#define CONCAT(a, b)            a ## b
#define CONCAT_EXP(a, b)   CONCAT(a, b)

#define ws2812_PORTREG  CONCAT_EXP(PORT,ws2812_port)
#define ws2812_DDRREG   CONCAT_EXP(DDR,ws2812_port)

#endif /* LIGHT_WS2812_H_ */
