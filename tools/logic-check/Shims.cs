namespace System.Windows.Media { public struct Color { public byte A,R,G,B; public static Color FromRgb(byte r,byte g,byte b)=>new Color{A=255,R=r,G=g,B=b}; public static Color FromArgb(byte a,byte r,byte g,byte b)=>new Color{A=a,R=r,G=g,B=b}; } public class ImageSource {} }
namespace System.Windows.Threading { public class Dispatcher {} }
namespace PCDynamicIsland.Views { public enum IslandMode { Compact, Media, Volume, Notice, Widget } }
