#ifndef CONFIG_H
#define CONFIG_H

#define FW_VERSION_MAJOR        3
#define FW_VERSION_MINOR        0

/* USB. VID 0x03EB принадлежит Microchip (Atmel); для серийного выпуска
   нужен свой VID/PID (например, бесплатно через pid.codes). */
#define USB_VID                 0x03EB
#define USB_PID                 0x20FE   /* новый PID: старый 0x20FF в Windows занят драйвером libusb */
#define USB_MANUFACTURER        L"Lion"
#define USB_PRODUCT             L"USB CPU-RAM"

/* Стрелки: ШИМ 8 бит, ~7.8 кГц.
   CPU: PC6 / OC1A (Timer1), RAM: PD0 / OC0B (Timer0). */
#define GAUGE_CPU_DDR           DDRC
#define GAUGE_CPU_BIT           6
#define GAUGE_RAM_DDR           DDRD
#define GAUGE_RAM_BIT           0

/* Подсветка: 4 x WS2812 на PB7 (настраивается в light_ws2812.h). */

/* Загрузчик LUFA CDC в последних 4 КБ флеша (фьюз BOOTSZ = 2048 слов). */
#define BOOTLOADER_START        0x3000
#define BOOTLOADER_SCAN_LENGTH  0x0200

#define DEFAULT_SMOOTHING       2
#define DEFAULT_TIMEOUT_S       3

#endif
