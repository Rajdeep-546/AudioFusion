using System.Runtime.InteropServices;
namespace AudioFusion;

// wlanapi.h WLAN_CONNECTION_ATTRIBUTES, WLAN_BSS_LIST and WLAN_BSS_ENTRY.
// Query the existing cache for the associated BSSID; never issue WlanScan.
internal static class ConnectedBss
{
    [StructLayout(LayoutKind.Sequential)]
    struct Entry {
        public uint SsidLength;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=32)] public byte[] Ssid;
        public uint PhyId;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=6)] public byte[] Bssid;
        public int BssType, PhyType, Rssi;
        public uint Quality;
        public byte InRegDomain;
        public ushort BeaconPeriod;
        public ulong Timestamp, HostTimestamp;
        public ushort Capability;
        public uint FrequencyKhz, RateCount;
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=126)] public ushort[] Rates;
        public uint IeOffset,IeSize;
    }
    [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint version,IntPtr reserved,out uint negotiated,out IntPtr handle);
    [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr handle,IntPtr reserved);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr data);
    [DllImport("wlanapi.dll")] static extern uint WlanQueryInterface(IntPtr handle,ref Guid id,int opcode,IntPtr reserved,out uint size,out IntPtr data,IntPtr type);
    [DllImport("wlanapi.dll")] static extern uint WlanGetNetworkBssList(IntPtr handle,ref Guid id,IntPtr ssid,int type,bool security,IntPtr reserved,out IntPtr list);
    public static int? FrequencyMHz(Guid id)
    {
        if(WlanOpenHandle(2,IntPtr.Zero,out _,out var handle)!=0) return null;
        try {
            if(WlanQueryInterface(handle,ref id,7,IntPtr.Zero,out var size,out var connection,IntPtr.Zero)!=0) return null;
            var address=new byte[6];
            try {
                if(size<566 || Marshal.ReadInt32(connection)!=1) return null;
                Marshal.Copy(connection+560,address,0,6);
            } finally { WlanFreeMemory(connection); }
            if(WlanGetNetworkBssList(handle,ref id,IntPtr.Zero,3,false,IntPtr.Zero,out var list)!=0) return null;
            try {
                int bytes=Marshal.ReadInt32(list),count=Marshal.ReadInt32(list,4),stride=Marshal.SizeOf<Entry>();
                if(bytes<8 || count<0 || count>(bytes-8)/stride) return null;
                for(int i=0;i<count;i++) {
                    var item=Marshal.PtrToStructure<Entry>(list+8+i*stride);
                    if(item.Bssid.SequenceEqual(address) && item.FrequencyKhz>0) return (int)(item.FrequencyKhz/1000);
                }
                return null;
            } finally { WlanFreeMemory(list); }
        } finally { WlanCloseHandle(handle,IntPtr.Zero); }
    }
}
