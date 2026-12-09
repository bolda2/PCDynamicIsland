import json, sys
p = sys.argv[1]
d = json.load(open(p, encoding="utf-8-sig"))
off = ["FootballEnabled", "RgbLighting", "RgbMusic", "RgbNotifications", "RgbVolume", "MouseLock", "GameBar", "GameCenter", "GameDashboard", "DiscordEnabled",
       "SpotifyUpNext", "WindowsNotifications", "ClipboardPreview", "SmartClipboard", "LinkCheck", "DeviceMemory", "DownloadCounter", "ScreenSleep", "IslandIQ",
       "SmartAwareness", "SoundCues", "UpdateCheckOnStart", "UpdateAutoInstall", "AdaptiveEffects", "AdaptiveIdleReduce", "AdaptiveNightDim", "EpicFreeGames",
       "GameWheelHotkey", "GamesInIsland", "FootballBigMatches", "RamadanCannon", "FocusGarden", "TeamCenter", "ClasicoMode"]
off += ["SystemWidget", "GpuWidget", "NetworkWidget", "BatteryWidget", "ThermalWidget", "BrightnessWidget", "MouseBatteryWidget", "HeadsetBatteryWidget",
        "WeatherWidget", "BatteryNotifications", "DeviceNotifications", "NetworkNotifications", "MouseBatteryNotifications", "HeadsetBatteryNotifications",
        "VolumeNotifications", "CalendarAlerts", "ReminderEnabled", "PrivacyIndicator", "SmartAssist", "ThermalAlerts", "SkyWatch", "WeatherAlerts"]
for k in off:
    d[k] = False
d["Position"] = 0
d["IslandScale"] = 1.0
json.dump(d, open(p, "w", encoding="utf-8"), indent=2)
print("devtour settings ready:", len(d))
