#ifndef GAUGES_H
#define GAUGES_H

#include <stdint.h>

#include "protocol.h"

enum
{
	GAUGE_CPU = 0,
	GAUGE_RAM = 1,
};

void Gauges_Init(void);

/* Целевое значение 0..255 (0..100 %), до калибровки. */
void Gauges_SetTarget(uint8_t gauge, uint8_t value);

/* Вызывается каждые 10 мс: калибровка, «механика» стрелки, вывод в ШИМ. */
void Gauges_Update(void);

/* Немедленно выключить ШИМ (перед переходом в загрузчик). */
void Gauges_Off(void);

#endif
