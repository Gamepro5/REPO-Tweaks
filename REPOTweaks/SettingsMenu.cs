using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace REPOTweaks
{
    /// <summary>
    /// A REPOTweaks section in the game's own Settings menu. The page is a copy of
    /// the game's Gameplay page with its rows replaced, so it looks and behaves
    /// like the others (mouse, keyboard and gamepad).
    /// </summary>
    [HarmonyPatch(typeof(MenuManager), nameof(MenuManager.PageOpen))]
    internal static class SettingsMenu
    {
        private const string Title = "REPOTweaks";
        private const string RowName = "REPOTweaks Row ";

        // Any value the game does not use itself.
        private const MenuPageIndex PageIndex = (MenuPageIndex)54310;

        // Row layout of the game's settings pages.
        private const float RowX = 3.8f;
        private const float RowWidth = 255f;
        private const float RowHeight = 23f;
        private const float FirstRowY = -66f;
        private const float RowSpacing = 32f;

        private static readonly Color HeadingColor = new Color(1f, 0.55f, 0f);

        private static Row[] rows;
        private static GameObject holder;
        private static bool buildFailed;

        // ---- The options ----------------------------------------------------

        private static Row[] MakeRows() => new[]
        {
            Heading("Just for you"),
            Slider("Field of view", Cfg.FieldOfView, 50, 110),
            Toggle("Noise cancellation", Cfg.NoiseCancellation),
            Slider("Voice gate (0 = off)", Cfg.VoiceGatePercent, 0, 95, 5, "%"),

            Heading("Host: shared health"),
            Toggle("Shared health", Cfg.SharedHealth),
            Choice("Each player gets", Cfg.SharedHealthMode, HealShareMode.Full, "FULL", HealShareMode.Split, "SPLIT"),

            Heading("Host: player health"),
            Slider("Health after revive", Cfg.RespawnHealth, 1, 200),
            Toggle("Start at full health", Cfg.StartMissionsAtFullHealth),

            Heading("Host: shared upgrades"),
            Toggle("Shared upgrades", Cfg.SharedUpgrades),
            Toggle("Include late joiners", Cfg.SharedUpgradesLateJoiners),

            Heading("Host: joining and voting"),
            Toggle("Join in the shop", Cfg.LateJoinInShop),
            Toggle("Map vote", Cfg.MapVote),

            Heading("Host: mission retry"),
            Toggle("Mission retry", Cfg.MissionRetry),
            Slider("Retries (0 = no limit)", Cfg.MissionRetryLimit, 0, 20),
            Toggle("Take back haul", Cfg.MissionRetryRestoreHaul),
            Toggle("Refill health", Cfg.MissionRetryRefillHealth),

            Heading("Host: valuable safety net"),
            Toggle("Safety net", Cfg.ValuableSafetyNet),
            Slider("Spare margin", Cfg.ValuableSafetyNetMargin, 1f, 0, 200, 10, "%"),
            Slider("Check every", Cfg.ValuableSafetyNetInterval, 1f, 1, 60, 1, "s"),
            Slider("Max items at once", Cfg.ValuableSafetyNetMaxItems, 1, 30),

            Heading("Host: shop prices"),
            Toggle("Custom prices", Cfg.ShopPrices),
            Slider("Upgrade price", Cfg.UpgradeCostMultiplier, 100f, 0, 500, 10, "%"),
            Slider("Upgrade price growth", Cfg.UpgradePriceIncreasePerPurchase, 100f, 0, 200, 10, "%"),
            Toggle("Team size discount", Cfg.UpgradePlayerCountDiscount),
            Slider("Health pack price", Cfg.HealthPackCostMultiplier, 100f, 0, 500, 10, "%"),

            Heading("Host: testing"),
            Toggle("Test chat commands", Cfg.TestCommands),
        };

        private enum RowKind
        {
            Heading,
            Toggle,
            Slider,
        }

        /// <summary>One line of the page. Toggles use 1 for the left button and 0 for the right.</summary>
        private sealed class Row
        {
            internal RowKind Kind;
            internal string Label;
            internal ConfigEntryBase Option;
            internal Func<int> Get;
            internal Func<int, object> ToOption;
            internal int Min, Max, Step;
            internal string Suffix = "";
            internal string Left, Right; // null = the game's translated ON and OFF

            internal void Set(int value)
            {
                if (value != Get())
                {
                    Plugin.SetOption(Option, ToOption(value));
                }
            }
        }

        private static Row Heading(string label) => new Row { Kind = RowKind.Heading, Label = label };

        private static Row Toggle(string label, ConfigEntry<bool> option) => new Row
        {
            Kind = RowKind.Toggle,
            Label = label,
            Option = option,
            Get = () => option.Value ? 1 : 0,
            ToOption = value => value == 1,
        };

        private static Row Choice<T>(string label, ConfigEntry<T> option, T left, string leftText, T right, string rightText) => new Row
        {
            Kind = RowKind.Toggle,
            Label = label,
            Option = option,
            Get = () => Equals(option.Value, left) ? 1 : 0,
            ToOption = value => value == 1 ? left : right,
            Left = leftText,
            Right = rightText,
        };

        private static Row Slider(string label, ConfigEntry<int> option, int min, int max, int step = 1, string suffix = "") => new Row
        {
            Kind = RowKind.Slider,
            Label = label,
            Option = option,
            Get = () => option.Value,
            ToOption = value => value,
            Min = min,
            Max = max,
            Step = step,
            Suffix = suffix,
        };

        /// <summary>For decimal options; the slider shows the option times <paramref name="scale"/>.</summary>
        private static Row Slider(string label, ConfigEntry<float> option, float scale, int min, int max, int step, string suffix) => new Row
        {
            Kind = RowKind.Slider,
            Label = label,
            Option = option,
            Get = () => Mathf.RoundToInt(option.Value * scale),
            ToOption = value => value / scale,
            Min = min,
            Max = max,
            Step = step,
            Suffix = suffix,
        };

        // ---- Opening pages --------------------------------------------------

        [HarmonyPrefix]
        private static void Prefix(MenuManager __instance, MenuPageIndex menuPageIndex)
        {
            if (menuPageIndex != MenuPageIndex.Settings || buildFailed ||
                __instance.menuPages.Any(p => p.menuPageIndex == PageIndex))
            {
                return;
            }
            try
            {
                __instance.menuPages.Add(new MenuManager.MenuPages { menuPageIndex = PageIndex, menuPage = BuildPage(__instance) });
            }
            catch (Exception e)
            {
                buildFailed = true;
                Plugin.Log.LogError($"The in-game settings page is unavailable; use the .cfg file instead. {e}");
            }
        }

        [HarmonyPostfix]
        private static void Postfix(MenuManager __instance, MenuPage __result, MenuPageIndex menuPageIndex)
        {
            if (!__result || buildFailed)
            {
                return;
            }
            try
            {
                if (menuPageIndex == MenuPageIndex.Settings)
                {
                    AddTab(__instance, __result);
                }
                else if (menuPageIndex == PageIndex)
                {
                    ConnectPage(__result);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Could not set up the in-game settings page: {e}");
            }
        }

        // ---- The button in the list of settings pages -----------------------

        private static void AddTab(MenuManager menus, MenuPage page)
        {
            var settings = page.GetComponent<MenuPageSettings>();
            MenuButton[] buttons = page.GetComponentsInChildren<MenuButton>();
            MenuButton back = buttons.First(b => Calls(b, nameof(MenuPageSettings.ButtonEventBack)));
            List<MenuButton> tabs = buttons.Where(b => b != back)
                .OrderByDescending(b => b.rectTransform.localPosition.y).ToList();
            MenuButton last = tabs[tabs.Count - 1];

            // Copy the original button: the one on screen has already been resized to its text.
            GameObject prefab = menus.menuPages.Find(p => p.menuPageIndex == MenuPageIndex.Settings).menuPage;
            Transform original = prefab.transform.Find(last.name);
            GameObject copy = Object.Instantiate(original ? original.gameObject : last.gameObject, last.transform.parent, false);
            copy.name = "Menu Button - " + Title;
            RemoveTranslation(copy);

            var tab = copy.GetComponent<MenuButton>();
            tab.buttonTextString = Title;
            tab.buttonText.text = Title;
            tab.buttonText.isRightToLeftText = false;
            var click = new Button.ButtonClickedEvent();
            click.AddListener(() =>
            {
                settings.SelectedTabSet();
                MenuManager.instance.PageCloseAllAddedOnTop();
                MenuManager.instance.PageAddOnTop(PageIndex);
            });
            copy.GetComponent<Button>().onClick = click;

            // Make room by moving the buttons closer together, down to a normal
            // step above the Back button at most.
            float top = tabs[0].rectTransform.localPosition.y;
            float bottom = last.rectTransform.localPosition.y;
            float step = tabs.Count > 1 ? (top - bottom) / (tabs.Count - 1) : 35f;
            bottom = Mathf.Min(bottom, Mathf.Max(bottom - 10f, back.rectTransform.localPosition.y + step));
            tabs.Add(tab);
            for (int i = 0; i < tabs.Count; i++)
            {
                MoveButton(tabs[i], Mathf.Lerp(top, bottom, (float)i / (tabs.Count - 1)));
            }
            tab.ResizeToText();
        }

        private static bool Calls(MenuButton button, string method)
        {
            UnityEventBase click = button.GetComponent<Button>().onClick;
            for (int i = 0; i < click.GetPersistentEventCount(); i++)
            {
                if (click.GetPersistentMethodName(i) == method) return true;
            }
            return false;
        }

        private static void MoveButton(MenuButton button, float y)
        {
            Vector3 position = button.rectTransform.localPosition;
            position.y = y;
            button.rectTransform.localPosition = position;
            // The button returns here whenever its text changes.
            button.originalButtonPosition.y = y;
        }

        // ---- Building the page (once) ---------------------------------------

        /// <summary>
        /// Builds the page under an inactive parent, where nothing on it runs, so it
        /// can stand in for one of the game's page prefabs.
        /// </summary>
        private static GameObject BuildPage(MenuManager menus)
        {
            rows ??= MakeRows();
            if (!holder)
            {
                holder = new GameObject("REPOTweaks.MenuTemplates") { hideFlags = HideFlags.HideAndDontSave };
                holder.SetActive(false);
                Object.DontDestroyOnLoad(holder);
            }

            GameObject source = menus.menuPages.Find(p => p.menuPageIndex == MenuPageIndex.SettingsGameplay).menuPage;
            GameObject page = Object.Instantiate(source, holder.transform, false);
            page.name = "Menu Page Settings " + Title;
            var menuPage = page.GetComponent<MenuPage>();
            menuPage.menuPageIndex = PageIndex;
            menuPage.menuHeaderName = Title;
            RemoveTranslation(menuPage.menuHeader.gameObject);
            menuPage.menuHeader.text = Title;
            // Not one of the game's groups of settings, so it can never reset those.
            page.GetComponent<MenuPageSettingsPage>().settingType = (DataDirector.SettingType)(int)PageIndex;

            Transform scroller = page.GetComponentInChildren<MenuScrollBox>(true).scroller;
            MenuButtonPopUp reset = scroller.GetComponentInChildren<MenuButtonPopUp>(true);
            MenuTwoOptions toggle = scroller.GetComponentInChildren<MenuTwoOptions>(true);
            MenuSlider slider = scroller.GetComponentsInChildren<MenuSlider>(true).First(s => s.hasBar && !s.hasCustomOptions);
            toggle.transform.SetParent(holder.transform, false);
            slider.transform.SetParent(holder.transform, false);
            foreach (Transform child in scroller.Cast<Transform>().ToList())
            {
                // The [ALWAYS ...] children belong to the scroll box itself.
                if (!child.name.StartsWith("[ALWAYS") && child != reset.transform)
                {
                    Object.DestroyImmediate(child.gameObject);
                }
            }

            reset.option1Event = new UnityEvent();
            reset.localizedBody = null;
            reset.bodyText = "Reset every REPOTweaks setting to its default?";
            PrepareToggle(toggle);
            PrepareSlider(slider);

            for (int i = 0; i < rows.Length; i++)
            {
                Row row = rows[i];
                GameObject item;
                switch (row.Kind)
                {
                    case RowKind.Heading: item = AddHeading(row, toggle, scroller); break;
                    case RowKind.Toggle: item = AddToggle(row, toggle, scroller); break;
                    default: item = AddSlider(row, slider, scroller); break;
                }
                item.name = RowName + i;
                ((RectTransform)item.transform).anchoredPosition = new Vector2(RowX, FirstRowY - i * RowSpacing);
            }

            Object.DestroyImmediate(toggle.gameObject);
            Object.DestroyImmediate(slider.gameObject);
            return page;
        }

        private static void PrepareToggle(MenuTwoOptions toggle)
        {
            RemoveTranslation(toggle.gameObject);
            RemoveGameSetting(toggle.gameObject);
            toggle.customEvents = true;
            toggle.customFetch = true;
            toggle.settingSet = false;
            toggle.onOption1 = new UnityEvent();
            toggle.onOption2 = new UnityEvent();
            toggle.fetchSetting = new UnityEvent();
        }

        private static void PrepareSlider(MenuSlider slider)
        {
            RemoveTranslation(slider.gameObject);
            RemoveGameSetting(slider.gameObject);
            slider.onChange = new UnityEvent();
            slider.stringAtStartOfValue = "";
        }

        private static GameObject AddHeading(Row row, MenuTwoOptions toggle, Transform scroller)
        {
            GameObject item = Object.Instantiate(ToggleLabel(toggle).gameObject, scroller, false);
            var rect = (RectTransform)item.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.sizeDelta = new Vector2(RowWidth, RowHeight);
            var text = item.GetComponent<TextMeshProUGUI>();
            text.text = row.Label;
            text.color = HeadingColor;
            text.margin = Vector4.zero;
            text.alignment = TextAlignmentOptions.Bottom;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.enableAutoSizing = false;
            text.fontSize = 18f;
            return item;
        }

        private static GameObject AddToggle(Row row, MenuTwoOptions template, Transform scroller)
        {
            MenuTwoOptions toggle = Object.Instantiate(template, scroller, false);
            toggle.settingName = row.Label;
            ToggleLabel(toggle).text = row.Label;
            if (row.Left != null)
            {
                toggle.localizedOption1Text = null;
                toggle.localizedOption2Text = null;
                toggle.option1Text = row.Left;
                toggle.option2Text = row.Right;
            }
            return toggle.gameObject;
        }

        private static GameObject AddSlider(Row row, MenuSlider template, Transform scroller)
        {
            MenuSlider slider = Object.Instantiate(template, scroller, false);
            slider.elementName = row.Label;
            slider.elementNameText.text = row.Label;
            slider.startValue = row.Min;
            slider.endValue = row.Max;
            slider.buttonSegmentJump = row.Step;
            slider.pointerSegmentJump = row.Step;
            slider.stringAtEndOfValue = row.Suffix;
            return slider.gameObject;
        }

        private static TextMeshProUGUI ToggleLabel(MenuTwoOptions toggle) =>
            toggle.GetComponentsInChildren<TextMeshProUGUI>(true)
                .First(t => t != toggle.option1TextMesh && t != toggle.option2TextMesh);

        /// <summary>Stops the game from putting its own translated text back.</summary>
        private static void RemoveTranslation(GameObject item)
        {
            foreach (var c in item.GetComponentsInChildren<LocalizeChangedUI>(true)) Object.DestroyImmediate(c);
            foreach (var c in item.GetComponentsInChildren<LocalizationChangedEvent>(true)) Object.DestroyImmediate(c);
        }

        /// <summary>Removes the scripts that tie a copied row to one of the game's own settings.</summary>
        private static void RemoveGameSetting(GameObject item)
        {
            foreach (MonoBehaviour c in item.GetComponents<MonoBehaviour>())
            {
                if (!(c is MenuTwoOptions || c is MenuSlider || c is MenuSettingElement || c is UIBehaviour))
                {
                    Object.DestroyImmediate(c);
                }
            }
        }

        // ---- Connecting an opened page to the options -----------------------

        /// <summary>Runs right after the page is created, before its rows start.</summary>
        private static void ConnectPage(MenuPage page)
        {
            Transform scroller = page.GetComponentInChildren<MenuScrollBox>(true).scroller;
            for (int i = 0; i < rows.Length; i++)
            {
                Row row = rows[i];
                Transform item = scroller.Find(RowName + i);
                if (row.Kind == RowKind.Toggle)
                {
                    var toggle = item.GetComponent<MenuTwoOptions>();
                    toggle.fetchSetting.AddListener(() => toggle.startSettingFetch = row.Get() == 1);
                    toggle.onOption1.AddListener(() => row.Set(1));
                    toggle.onOption2.AddListener(() => row.Set(0));
                }
                else if (row.Kind == RowKind.Slider)
                {
                    var slider = item.GetComponent<MenuSlider>();
                    slider.settingsValue = Mathf.InverseLerp(row.Min, row.Max, row.Get());
                    slider.onChange.AddListener(() => row.Set(slider.currentValue));
                }
            }
            scroller.GetComponentInChildren<MenuButtonPopUp>(true).option1Event.AddListener(ResetAll);
        }

        private static void ResetAll()
        {
            foreach (Row row in rows)
            {
                if (row.Option != null)
                {
                    Plugin.SetOption(row.Option, row.Option.DefaultValue);
                }
            }
            // Reopen the page to show the new values, as the game's own pages do.
            MenuManager.instance.PageCloseAllAddedOnTop();
            MenuManager.instance.PageAddOnTop(PageIndex);
        }
    }
}
