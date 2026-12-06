#include "gauges.h"
#include "config.h"
#include "settings.h"

#include <avr/io.h>

/* Положение и скорость стрелки в формате Q8 (1 единица ШИМ = 256). */
static int32_t Position[GAUGE_COUNT];
static int32_t Velocity[GAUGE_COUNT];
static uint8_t Target[GAUGE_COUNT];

/* Жёсткость и демпфирование «пружины» для уровней сглаживания 1..3 при шаге 10 мс.
   Подобраны близко к критическому демпфированию: стрелка движется плавно,
   без рывков и без заметного перелёта. Время до 90 %: ~0.1 / 0.17 / 0.32 с. */
static const uint8_t Stiffness[4] = {0, 16, 6, 2};
static const uint8_t Damping[4]   = {0, 96, 58, 35};

void Gauges_Init(void)
{
	GAUGE_CPU_DDR |= (1 << GAUGE_CPU_BIT);
	GAUGE_RAM_DDR |= (1 << GAUGE_RAM_BIT);

	/* Timer1: Fast PWM 8 бит, неинвертирующий выход OC1A, делитель 8 -> ~7.8 кГц.
	   Прерывание по переполнению даёт системный тик (см. main.c). */
	OCR1A  = 0;
	TCCR1A = (1 << COM1A1) | (1 << WGM10);
	TCCR1B = (1 << WGM12) | (1 << CS11);

	/* Timer0: Fast PWM, неинвертирующий выход OC0B, делитель 8 -> ~7.8 кГц. */
	OCR0B  = 0;
	TCCR0A = (1 << COM0B1) | (1 << WGM01) | (1 << WGM00);
	TCCR0B = (1 << CS01);
}

void Gauges_SetTarget(uint8_t gauge, uint8_t value)
{
	if (gauge < GAUGE_COUNT)
		Target[gauge] = value;
}

/* Кусочно-линейная калибровка: 11 точек на шкале 0..100 %. */
static uint8_t Calibrate(uint8_t gauge, uint8_t value)
{
	const uint8_t* table = Settings.calibration[gauge];

	uint16_t scaled   = (uint16_t)value * (CAL_POINTS - 1);
	uint8_t  segment  = scaled / 255;
	uint8_t  fraction = scaled % 255;

	if (segment >= CAL_POINTS - 1)
		return table[CAL_POINTS - 1];

	int16_t from = table[segment];
	int16_t to   = table[segment + 1];
	return (uint8_t)(from + ((to - from) * (int16_t)fraction + (to >= from ? 127 : -127)) / 255);
}

void Gauges_Update(void)
{
	uint8_t level = Settings.smoothing;
	uint8_t output[GAUGE_COUNT];

	for (uint8_t gauge = 0; gauge < GAUGE_COUNT; gauge++)
	{
		int32_t target = (int32_t)Calibrate(gauge, Target[gauge]) << 8;

		if (level == 0)
		{
			Position[gauge] = target;
			Velocity[gauge] = 0;
		}
		else
		{
			Velocity[gauge] += ((target - Position[gauge]) * Stiffness[level] - Velocity[gauge] * Damping[level]) >> 8;
			Position[gauge] += Velocity[gauge];

			if (Position[gauge] < 0)
			{
				Position[gauge] = 0;
				Velocity[gauge] = 0;
			}
			else if (Position[gauge] > (255L << 8))
			{
				Position[gauge] = 255L << 8;
				Velocity[gauge] = 0;
			}
		}

		output[gauge] = (uint8_t)((Position[gauge] + 128) >> 8);
	}

	OCR1A = output[GAUGE_CPU];
	OCR0B = output[GAUGE_RAM];
}

void Gauges_Off(void)
{
	TCCR1A = 0;
	TCCR1B = 0;
	TCCR0A = 0;
	TCCR0B = 0;
	TIMSK0 = 0;
	TIMSK1 = 0;
	PORTC &= ~(1 << GAUGE_CPU_BIT);
	PORTD &= ~(1 << GAUGE_RAM_BIT);
}
