#ifndef BOOTLOADER_H
#define BOOTLOADER_H

#include <stdbool.h>

/* true, если в загрузочной секции найден LUFA CDC-загрузчик, в который можно перейти. */
bool Bootloader_IsAvailable(void);

/* Отключиться от USB и передать управление загрузчику. Не возвращается,
   если загрузчик найден. */
void Bootloader_Enter(void);

#endif
