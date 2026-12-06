#ifndef SETTINGS_H
#define SETTINGS_H

#include <stdbool.h>
#include <stdint.h>

#include "protocol.h"

typedef struct
{
	uint8_t smoothing;                          /* 0..3 */
	uint8_t timeoutSeconds;                     /* 1..60 */
	uint8_t calibration[GAUGE_COUNT][CAL_POINTS];
} Settings_t;

extern Settings_t Settings;

/* Загрузить из EEPROM; при пустой или повреждённой EEPROM берутся значения
   по умолчанию. Возвращает true, если в EEPROM были сохранённые данные. */
bool Settings_Load(void);
void Settings_Save(void);
void Settings_ResetCalibration(void);
bool Settings_IsSaved(void);

#endif
