// Integration probe (not packaged): overly long texts everywhere the auto config page shows text.
using BepInEx;
using BepInEx.Configuration;

namespace MMLongProbe
{
    [BepInPlugin("aoqmm.test.longprobe", "An Extremely Long Mod Name That Keeps Going Well Past The Width Of Any Tab Or Row In The Panel", "1.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ConfigEntry<bool> LongToggle;
        internal static ConfigEntry<string> LongText;
        internal static ConfigEntry<float> LongSlider;
        internal static ConfigEntry<bool> LongButtonNow;

        private void Awake()
        {
            const string sec = "A Section Name That Is Much Too Long To Fit In One Header Line Of The Mod Manager Panel";
            LongToggle = Config.Bind(sec, "ThisToggleKeyNameIsDeliberatelyVeryVeryLongSoThatTheRowLabelMustScrollOrBeCutOff", true,
                "A long description. " + new string('x', 0) + "This description goes on and on so that the footer tooltip and the info popup have to wrap it over several lines, " +
                "with some more words after that to make sure it needs at least three or four lines even on the widest panel setting there is.");
            LongText = Config.Bind(sec, "LongStringValue", "This string value is far longer than the value box of a text field row and must be cut off or scrolled, not overflow the row",
                "A string whose value overflows its box.");
            LongSlider = Config.Bind(sec, "SliderWithAnAbsurdlyLongNameThatCompetesWithTheSliderControlForSpace", 0.5f,
                new ConfigDescription("Slider with a long label.", new AcceptableValueRange<float>(0f, 1f)));
            LongButtonNow = Config.Bind("Actions", "RunTheProbeActionWithAVeryLongButtonCaptionThatOverflowsNow", false,
                "Button: logs one line when pressed.");
            LongButtonNow.SettingChanged += (_, __) => { if (LongButtonNow.Value) { Logger.LogInfo("LONGPROBE button pressed"); LongButtonNow.Value = false; } };
        }
    }
}
