using System;

namespace Zedepe.FanControl
{
    internal interface IEcAccess : IDisposable
    {
        string Description { get; }

        // Fills the registers the controller needs; the firmware id (0xF0-0xFF) only when asked.
        bool TryReadSnapshot(bool includeFirmware, out byte[] registers, out string error);

        bool Write(int register, int value, out string error);
    }
}
