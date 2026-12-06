using System;
using System.Diagnostics;
using System.Threading;

namespace Zedepe.FanControl
{
    internal interface IPortIo
    {
        bool ReadPort(int port, out byte value);
        bool WritePort(int port, byte value);
    }

    // ACPI embedded-controller byte protocol on ports 0x62/0x66, same sequence and
    // retry counts as NoteBook FanControl's EmbeddedControllerBase.
    internal sealed class EcProtocol
    {
        private const int CommandPort = 0x66;
        private const int DataPort = 0x62;
        private const byte ReadCommand = 0x80;
        private const byte WriteCommand = 0x81;
        private const byte OutputBufferFull = 0x01;
        private const byte InputBufferFull = 0x02;

        private const int Attempts = 5;
        private const int FastPolls = 500;
        private const int SlowWaitMs = 20;
        private const int SkipReadWaitAfterFailures = 20;

        private readonly IPortIo io;
        private int readWaitFailures;

        public EcProtocol(IPortIo io)
        {
            this.io = io;
        }

        public bool TryReadRegister(byte register, out byte value)
        {
            value = 0;
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                if (TryReadOnce(register, out value)) return true;
            }
            return false;
        }

        public bool TryWriteRegister(byte register, byte value)
        {
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                if (TryWriteOnce(register, value)) return true;
            }
            return false;
        }

        private bool TryReadOnce(byte register, out byte value)
        {
            value = 0;
            if (!WaitInputBufferEmpty()) return false;
            if (!io.WritePort(CommandPort, ReadCommand)) return false;
            if (!WaitInputBufferEmpty()) return false;
            if (!io.WritePort(DataPort, register)) return false;
            if (!WaitInputBufferEmpty()) return false;
            if (!WaitOutputBufferFull()) return false;
            return io.ReadPort(DataPort, out value);
        }

        private bool TryWriteOnce(byte register, byte value)
        {
            if (!WaitInputBufferEmpty()) return false;
            if (!io.WritePort(CommandPort, WriteCommand)) return false;
            if (!WaitInputBufferEmpty()) return false;
            if (!io.WritePort(DataPort, register)) return false;
            if (!WaitInputBufferEmpty()) return false;
            return io.WritePort(DataPort, value);
        }

        private bool WaitInputBufferEmpty()
        {
            return WaitForStatus(InputBufferFull, false);
        }

        // Some ECs never raise the output flag; after repeated misses the wait is skipped, as NBFC does.
        private bool WaitOutputBufferFull()
        {
            if (readWaitFailures > SkipReadWaitAfterFailures) return true;
            if (WaitForStatus(OutputBufferFull, true))
            {
                readWaitFailures = 0;
                return true;
            }
            readWaitFailures++;
            return false;
        }

        private bool WaitForStatus(byte flag, bool wantSet)
        {
            byte status;
            for (int i = 0; i < FastPolls; i++)
            {
                if (!io.ReadPort(CommandPort, out status)) return false;
                if (((status & flag) != 0) == wantSet) return true;
            }

            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < SlowWaitMs)
            {
                Thread.Sleep(1);
                if (!io.ReadPort(CommandPort, out status)) return false;
                if (((status & flag) != 0) == wantSet) return true;
            }
            return false;
        }
    }
}
