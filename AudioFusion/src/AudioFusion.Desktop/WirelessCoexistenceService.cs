namespace AudioFusion;
internal static class WirelessCoexistenceService
{
    public static string Assess(string band,int bluetoothInputs,bool scanning)
    {
        if(bluetoothInputs==0) return "Insufficient information · no open Bluetooth input observed.";
        if(band=="2.4 GHz") return scanning || bluetoothInputs>1
            ? "High risk · 2.4 GHz overlap plus discovery or multiple incoming links."
            : "Moderate risk · Bluetooth and laptop Wi-Fi share the 2.4 GHz band.";
        if(scanning || bluetoothInputs>1) return "Moderate risk · discovery or several Bluetooth links during playback.";
        return band is "5 GHz" or "6 GHz" ? "Lower risk · laptop Wi-Fi is outside the Bluetooth band. Phone band and headset link still matter." : "Insufficient information · connected Wi-Fi band unknown.";
    }
}
