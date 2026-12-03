using System;

namespace PCDynamicIsland.Core;

/// <summary>
/// Decides whether a paired Bluetooth device is a mouse or an audio headset from the numbers Windows exposes
/// (Class of Device for Bluetooth Classic, GAP Appearance for Bluetooth LE). Anything else returns null and is ignored.
/// Bit layouts are from the Bluetooth SIG assigned-numbers documents as remembered; unverified against real devices.
/// </summary>
public static class BluetoothClassifier
{
    /// <summary>Class of Device: bits 8-12 = major class (4 = Audio/Video, 5 = Peripheral), bits 2-7 = minor class.</summary>
    public static DeviceKind? FromClassOfDevice(uint rawCod)
    {
        uint major = (rawCod >> 8) & 0x1F;
        uint minor = (rawCod >> 2) & 0x3F;
        if (major == 0x05)
        {
            // Peripheral: the top two bits of the minor field say keyboard (01), pointing device (10) or combo (11).
            uint kind = (minor >> 4) & 0x03;
            return kind is 2 or 3 ? DeviceKind.Mouse : null;
        }
        if (major == 0x04)
        {
            // Audio/Video minors for personal listening devices: 1 wearable headset, 2 hands-free, 6 headphones, 7 portable audio.
            return minor is 1 or 2 or 6 or 7 ? DeviceKind.Headset : null;
        }
        return null;
    }

    /// <summary>GAP appearance: category = value &gt;&gt; 6, sub-category = value &amp; 0x3F. HID (0x0F) sub 2 = mouse; Wearable Audio Device (0x21 hex = 33) = earbud / headset / headphones / neck band.</summary>
    public static DeviceKind? FromAppearance(ushort appearance)
    {
        int category = appearance >> 6, sub = appearance & 0x3F;
        if (category == 0x0F) return sub == 2 ? DeviceKind.Mouse : null;
        if (category == 0x21) return sub is >= 1 and <= 4 ? DeviceKind.Headset : null;
        return null;
    }

    /// <summary>
    /// Windows reports one battery value per Bluetooth device (when the device exposes it over the Battery Service or the HFP battery
    /// indicator). A value outside 0..100 is treated as "not available" rather than clamped.
    /// </summary>
    public static int? ValidPercent(object? raw)
    {
        int? v = raw switch
        {
            byte b => b,
            sbyte sb => sb,
            short s => s,
            ushort us => us,
            int i => i,
            uint ui => ui <= int.MaxValue ? (int)ui : null,
            long l => l is >= 0 and <= 1000 ? (int)l : null,
            _ => null
        };
        return v is >= 0 and <= 100 ? v : null;
    }
}
