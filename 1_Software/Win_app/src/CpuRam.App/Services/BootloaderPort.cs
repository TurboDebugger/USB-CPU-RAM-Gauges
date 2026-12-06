using System;
using System.IO;
using System.IO.Ports;
using System.Management;
using System.Text.RegularExpressions;
using CpuRam.Core.Firmware;

namespace CpuRam.App.Services;

/// <summary>Поиск COM-порта загрузчика LUFA CDC (VID 03EB PID 204A) через WMI.</summary>
public sealed partial class BootloaderPort : IBootloaderPort
{
    public string? Find()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"SELECT Name FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB\\VID_03EB&PID_204A%'");

            foreach (ManagementBaseObject device in searcher.Get())
            {
                using (device)
                {
                    Match match = ComPattern().Match(device["Name"] as string ?? "");
                    if (match.Success)
                        return match.Groups[1].Value;
                }
            }
        }
        catch (ManagementException)
        {
        }

        return null;
    }

    public Stream Open(string portName)
    {
        var port = new SerialPort(portName, 115200)
        {
            ReadTimeout = 200,
            WriteTimeout = 2000,
            DtrEnable = true,
            RtsEnable = true,
        };
        port.Open();
        return new OwningStream(port);
    }

    [GeneratedRegex(@"\((COM\d+)\)")]
    private static partial Regex ComPattern();

    /// <summary>Поток порта, который при закрытии закрывает и сам SerialPort.</summary>
    private sealed class OwningStream(SerialPort port) : Stream
    {
        private readonly Stream _inner = port.BaseStream;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override bool CanTimeout => true;
        public override int ReadTimeout { get => port.ReadTimeout; set => port.ReadTimeout = value; }
        public override int WriteTimeout { get => port.WriteTimeout; set => port.WriteTimeout = value; }
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
        public override void Flush() => _inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    port.Close();
                }
                catch (IOException)
                {
                    // Порт исчезает, когда загрузчик перезапускает устройство.
                }

                port.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
