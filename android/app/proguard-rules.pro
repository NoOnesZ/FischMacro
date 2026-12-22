# Keep Android manifest components & core enums used via valueOf()
-keep public class id.romulti.fisch.MainActivity { *; }
-keep public class id.romulti.fisch.FischCaptureService { *; }
-keep public class id.romulti.fisch.FischTouchService { *; }
-keepclassmembers enum id.romulti.fisch.core.** {
    public static **[] values();
    public static ** valueOf(java.lang.String);
}
