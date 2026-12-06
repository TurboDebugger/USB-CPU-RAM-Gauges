#include "settings.h"
#include "config.h"

#include <avr/eeprom.h>
#include <util/crc16.h>

#define SETTINGS_MAGIC  0xC3A1

typedef struct
{
	uint16_t   magic;
	Settings_t data;
	uint8_t    crc;
} StoredSettings_t;

static StoredSettings_t EEMEM StoredSettings;

Settings_t Settings;
static bool Saved;

static uint8_t Crc8(const uint8_t* data, uint8_t length)
{
	uint8_t crc = 0;
	while (length--)
		crc = _crc8_ccitt_update(crc, *data++);
	return crc;
}

void Settings_ResetCalibration(void)
{
	for (uint8_t gauge = 0; gauge < GAUGE_COUNT; gauge++)
	{
		for (uint8_t point = 0; point < CAL_POINTS; point++)
			Settings.calibration[gauge][point] = (uint8_t)(((uint16_t)point * 255 + (CAL_POINTS - 1) / 2) / (CAL_POINTS - 1));
	}
}

static void Settings_Defaults(void)
{
	Settings.smoothing      = DEFAULT_SMOOTHING;
	Settings.timeoutSeconds = DEFAULT_TIMEOUT_S;
	Settings_ResetCalibration();
}

bool Settings_Load(void)
{
	StoredSettings_t stored;
	eeprom_read_block(&stored, &StoredSettings, sizeof(stored));

	Saved = (stored.magic == SETTINGS_MAGIC) &&
	        (stored.crc == Crc8((const uint8_t*)&stored.data, sizeof(stored.data)));

	if (Saved)
		Settings = stored.data;
	else
		Settings_Defaults();

	if (Settings.smoothing > 3)
		Settings.smoothing = DEFAULT_SMOOTHING;
	if (Settings.timeoutSeconds == 0 || Settings.timeoutSeconds > 60)
		Settings.timeoutSeconds = DEFAULT_TIMEOUT_S;

	return Saved;
}

void Settings_Save(void)
{
	StoredSettings_t stored;
	stored.magic = SETTINGS_MAGIC;
	stored.data  = Settings;
	stored.crc   = Crc8((const uint8_t*)&stored.data, sizeof(stored.data));

	/* eeprom_update_block пишет только изменившиеся байты и бережёт ресурс EEPROM. */
	eeprom_update_block(&stored, &StoredSettings, sizeof(stored));
	Saved = true;
}

bool Settings_IsSaved(void)
{
	return Saved;
}
