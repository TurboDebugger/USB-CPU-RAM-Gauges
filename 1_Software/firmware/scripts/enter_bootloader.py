"""
PlatformIO: перед прошивкой перевести устройство в загрузчик и найти его COM-порт.

1. Если загрузчик уже запущен (COM-порт VID 03EB PID 204A), прошиваем сразу.
2. Иначе шлём устройству HID-команду CMD_ENTER_BOOTLOADER и ждём появления порта.
3. Если устройство не найдено или на нём старая прошивка без этой команды,
   просим один раз нажать кнопку сброса и ждём порт.

Порт можно задать вручную через upload_port в platformio.ini, тогда скрипт ничего не делает.
"""

import subprocess
import sys
import time

Import("env")  # noqa: F821  (PlatformIO SCons)

APP_VID, APP_PID = 0x03EB, 0x20FE
BOOT_VID, BOOT_PID = 0x03EB, 0x204A

REPORT_SIZE = 16
CMD_ENTER_BOOTLOADER = 0x7F


def find_bootloader_port():
    from serial.tools import list_ports

    for port in list_ports.comports():
        if port.vid == BOOT_VID and port.pid == BOOT_PID:
            return port.device
    return None


def import_hid():
    try:
        import hid
        return hid
    except ImportError:
        pass

    print("Устанавливаю пакет hidapi для связи с устройством...")
    result = subprocess.run([env.subst("$PYTHONEXE"), "-m", "pip", "install", "--quiet", "hidapi"])  # noqa: F821
    if result.returncode != 0:
        return None

    try:
        import hid
        return hid
    except ImportError:
        return None


def request_bootloader():
    """Возвращает True, если команда отправлена хотя бы одному устройству."""
    hid = import_hid()
    if hid is None:
        print("Не удалось загрузить hidapi, переход в загрузчик по команде недоступен.")
        return False

    report = bytes([0, CMD_ENTER_BOOTLOADER]) + b"BOOT" + bytes(REPORT_SIZE - 5)

    for info in hid.enumerate(APP_VID, APP_PID):
        device = hid.device()
        try:
            device.open_path(info["path"])
            device.write(report)
            return True
        except (IOError, OSError) as error:
            print("Не удалось отправить команду устройству: %s" % error)
        finally:
            device.close()

    return False


def wait_for_port(seconds):
    deadline = time.time() + seconds
    while time.time() < deadline:
        port = find_bootloader_port()
        if port:
            return port
        time.sleep(0.2)
    return None


def before_upload(source, target, env):
    if env.GetProjectOption("upload_port", None):
        return

    port = find_bootloader_port()

    if not port:
        if request_bootloader():
            print("Устройство переходит в режим прошивки...")
            port = wait_for_port(10)

        if not port:
            print("")
            print("Устройство не перешло в загрузчик автоматически.")
            print("Нажмите кнопку сброса на устройстве (нужно только для старой прошивки).")
            port = wait_for_port(30)

    if not port:
        sys.stderr.write("Загрузчик не найден: нет COM-порта VID 03EB PID 204A.\n")
        env.Exit(1)

    # Даём Windows закончить настройку порта.
    time.sleep(0.7)
    print("Загрузчик найден на %s" % port)
    env.Replace(UPLOAD_PORT=port)


env.AddPreAction("upload", before_upload)  # noqa: F821
