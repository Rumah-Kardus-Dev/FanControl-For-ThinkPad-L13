using System;

namespace Zedepe.FanControl
{
    internal enum LinkState
    {
        Starting,
        Online,
        ProbeMissing,
        ReadError,
        UnsupportedEc
    }

    internal sealed class FanStatus
    {
        public LinkState Link = LinkState.Starting;
        public string Message = string.Empty;
        public bool HasTemperature;
        public int TemperatureC;
        public bool ForcedByApp;
        public bool OverrideBitSet;
        public int FanPercentEstimate = -1;
        public string FirmwareId = string.Empty;
        public string AccessMode = string.Empty;
        public byte ModeFlag;
        public byte FanTarget;
        public byte FanMeasured;
        public int TakeoverC;
        public int ReleaseC;
        public DateTime Time = DateTime.Now;
    }
}
