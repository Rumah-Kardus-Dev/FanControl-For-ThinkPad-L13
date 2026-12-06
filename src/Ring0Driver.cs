using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Zedepe.FanControl
{
    // Loads the signed WinRing0 kernel driver (service WinRing0_1_2_0) and exposes raw port I/O.
    // Service flow, device name and IOCTL codes were taken from the OpenHardwareMonitor build NBFC ships.
    internal sealed class Ring0Driver : IPortIo, IDisposable
    {
        private const string ServiceId = "WinRing0_1_2_0";
        private const string DevicePath = "\\\\.\\WinRing0_1_2_0";

        private const uint ReadPortCode = (40000u << 16) | (1u << 14) | (2099u << 2);
        private const uint WritePortCode = (40000u << 16) | (2u << 14) | (2102u << 2);

        private const uint ScManagerAllAccess = 0xF003F;
        private const uint ServiceAllAccess = 0xF01FF;
        private const uint ServiceKernelDriver = 1;
        private const uint ServiceDemandStart = 3;
        private const uint ServiceErrorNormal = 1;
        private const uint ServiceControlStop = 1;
        private const int ErrorServiceExists = 1073;
        private const int ErrorServiceAlreadyRunning = 1056;

        private readonly object gate = new object();
        private SafeFileHandle device;
        private bool installedByUs;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WritePortInput
        {
            public uint PortNumber;
            public byte Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ServiceStatus
        {
            public uint ServiceType;
            public uint CurrentState;
            public uint ControlsAccepted;
            public uint Win32ExitCode;
            public uint ServiceSpecificExitCode;
            public uint CheckPoint;
            public uint WaitHint;
        }

        [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenSCManager(string machineName, string databaseName, uint access);

        [DllImport("advapi32.dll", EntryPoint = "CreateServiceW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateService(IntPtr manager, string serviceName, string displayName, uint access,
            uint serviceType, uint startType, uint errorControl, string binaryPath, string loadOrderGroup,
            IntPtr tagId, string dependencies, string startName, string password);

        [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenService(IntPtr manager, string serviceName, uint access);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool StartService(IntPtr service, uint argumentCount, string[] arguments);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ControlService(IntPtr service, uint control, out ServiceStatus status);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteService(IntPtr service);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseServiceHandle(IntPtr handle);

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security,
            uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControlRead(SafeFileHandle device, uint code, ref uint input, uint inputSize,
            out uint output, uint outputSize, out uint returned, IntPtr overlapped);

        [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControlWrite(SafeFileHandle device, uint code, ref WritePortInput input,
            uint inputSize, IntPtr output, uint outputSize, out uint returned, IntPtr overlapped);

        public static Ring0Driver TryOpen(string driverPath, out string error)
        {
            error = null;
            Ring0Driver driver = new Ring0Driver();
            try
            {
                // Another program (NBFC, HWiNFO) may already have loaded the driver; reuse it.
                if (driver.OpenDevice()) return driver;

                if (!File.Exists(driverPath))
                {
                    error = "The driver file was not found: " + driverPath;
                    return null;
                }
                if (!driver.InstallAndStart(driverPath, out error))
                {
                    driver.Dispose();
                    return null;
                }
                if (!driver.OpenDevice())
                {
                    error = "The driver started but its device could not be opened: " + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    driver.Dispose();
                    return null;
                }
                return driver;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                driver.Dispose();
                return null;
            }
        }

        public bool ReadPort(int port, out byte value)
        {
            value = 0;
            lock (gate)
            {
                if (device == null) return false;
                uint input = (uint)port;
                uint output;
                uint returned;
                if (!DeviceIoControlRead(device, ReadPortCode, ref input, 4, out output, 4, out returned, IntPtr.Zero))
                    return false;
                value = (byte)(output & 0xFF);
                return true;
            }
        }

        public bool WritePort(int port, byte value)
        {
            lock (gate)
            {
                if (device == null) return false;
                WritePortInput input = new WritePortInput();
                input.PortNumber = (uint)port;
                input.Value = value;
                uint returned;
                return DeviceIoControlWrite(device, WritePortCode, ref input, 5, IntPtr.Zero, 0, out returned, IntPtr.Zero);
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (device != null)
                {
                    device.Dispose();
                    device = null;
                }
            }
            if (installedByUs)
            {
                installedByUs = false;
                RemoveService();
            }
        }

        private bool OpenDevice()
        {
            SafeFileHandle handle = CreateFile(DevicePath, 0xC0000000, 0, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                return false;
            }
            lock (gate) { device = handle; }
            return true;
        }

        private bool InstallAndStart(string driverPath, out string error)
        {
            error = null;
            IntPtr manager = OpenSCManager(null, null, ScManagerAllAccess);
            if (manager == IntPtr.Zero)
            {
                error = "Could not open the service manager: " + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            try
            {
                IntPtr service = CreateDriverService(manager, driverPath);
                if (service == IntPtr.Zero && Marshal.GetLastWin32Error() == ErrorServiceExists)
                {
                    // A stale entry from an earlier run: remove it and register it again.
                    IntPtr stale = OpenService(manager, ServiceId, ServiceAllAccess);
                    if (stale != IntPtr.Zero)
                    {
                        DeleteService(stale);
                        CloseServiceHandle(stale);
                        Thread.Sleep(1000);
                    }
                    service = CreateDriverService(manager, driverPath);
                }

                if (service == IntPtr.Zero)
                {
                    error = "Could not register the driver: " + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return false;
                }

                try
                {
                    if (!StartService(service, 0, null) && Marshal.GetLastWin32Error() != ErrorServiceAlreadyRunning)
                    {
                        error = "Could not start the driver: " + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                        DeleteService(service);
                        return false;
                    }
                    installedByUs = true;
                    return true;
                }
                finally
                {
                    CloseServiceHandle(service);
                }
            }
            finally
            {
                CloseServiceHandle(manager);
            }
        }

        private static IntPtr CreateDriverService(IntPtr manager, string driverPath)
        {
            return CreateService(manager, ServiceId, ServiceId, ServiceAllAccess, ServiceKernelDriver,
                ServiceDemandStart, ServiceErrorNormal, driverPath, null, IntPtr.Zero, null, null, null);
        }

        private static void RemoveService()
        {
            try
            {
                IntPtr manager = OpenSCManager(null, null, ScManagerAllAccess);
                if (manager == IntPtr.Zero) return;
                try
                {
                    IntPtr service = OpenService(manager, ServiceId, ServiceAllAccess);
                    if (service == IntPtr.Zero) return;
                    try
                    {
                        ServiceStatus status;
                        ControlService(service, ServiceControlStop, out status);
                        DeleteService(service);
                    }
                    finally
                    {
                        CloseServiceHandle(service);
                    }
                }
                finally
                {
                    CloseServiceHandle(manager);
                }
            }
            catch (Exception ex)
            {
                Logger.Write("Could not remove the driver service: " + ex.Message);
            }
        }
    }
}
