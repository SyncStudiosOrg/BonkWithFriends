using System.Collections;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts.Game.Other;
using Assets.Scripts.Managers;
using Il2CppSystem;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Steamworks;
using Megabonk.BonkWithFriends.Networking;
using Megabonk.BonkWithFriends.Networking.Steam;
using Megabonk.BonkWithFriends.Networking.Messages.Server;
using UnityEngine.Localization.Components;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Megabonk.BonkWithFriends.UI.Networking;

namespace Megabonk.BonkWithFriends.UI {
    public static class MultiplayerUI {
        private const string MOTD_URL = "https://gist.githubusercontent.com/HHG-r00tz/7e0bcb8576664f7b48a9012563ef56fd/raw";

        private const string MOTD_URL_NO_DLL = "https://gist.githubusercontent.com/HHG-r00tz/a7ff6a57a06a5cfe1cbebcac023014e0/raw";

        // Hash of the last MOTD the player saw. Not a setting, so it isn't in the config.
        private const string MOTD_LAST_SEEN_KEY = "BWF.LastSeenMotdHash";

        public static GameObject MultiplayerMenu;
        public static GameObject PopupWindow;
        public static GameObject LobbyMenu;
        public static GameObject LobbyName;

        private static readonly Dictionary<CSteamID, GameObject> MemberRows = new Dictionary<CSteamID, GameObject>();

        public static void ShowPopup() {
            if (PopupWindow) return;

            // The Steam DLL is missing and the game will quit, so always show this.
            if (BonkWithFriendsMod.IsSteamApiDllMissing) {
                var textComponent = CreatePopupWindow();
                if (textComponent != null)
                    CoroutineRunner.Start(FetchMOTDInto(textComponent, MOTD_URL_NO_DLL, quitAfter: true));
                return;
            }

            // Only show the MOTD if it's new, not on every visit to the main menu.
            CoroutineRunner.Start(CheckMotdThenShow());
        }

        private static TextMeshProUGUI CreatePopupWindow() {
            var ui = GameObject.Find("UI");
            var tabs = ui.transform.Find("Tabs");
            var creditsWindow = tabs.Find("W_Credits");

            PopupWindow = Object.Instantiate(creditsWindow.gameObject, tabs, false);
            PopupWindow.name = "BWFPopupWindow";

            var bwfPopupTitle = PopupWindow.transform.Find("Header/Header/T_Title");
            if (bwfPopupTitle) {
                var tmpComponent = bwfPopupTitle.GetComponent<TextMeshProUGUI>();
                if (tmpComponent) {
                    var loc = tmpComponent.GetComponent<LocalizeStringEvent>();
                    if (loc) loc.enabled = false;

                    tmpComponent.text = "BonkWithFriends Notice";
                }
            }

            TextMeshProUGUI textComponent = null;
            var popupWindowText = PopupWindow.transform.Find("WindowLayers/Content/ScrollRect/ContentEntries/T_Title");
            if (popupWindowText) {
                textComponent = popupWindowText.GetComponent<TextMeshProUGUI>();
                if (textComponent)
                    textComponent.text = "Loading...";
            }

            var bwfPopupBackBtn = PopupWindow.transform.Find("Header/Header/B_Back").GetComponent<Button>();
            bwfPopupBackBtn.onClick.SetPersistentListenerState(0, UnityEventCallState.Off);
            bwfPopupBackBtn.enabled = false;

            popupWindowText.gameObject.AddComponent<TMPLinkHandler>();

            PopupWindow.SetActive(true);

            WindowManager.activeWindow?.FindAllButtonsInWindow();
            return textComponent;
        }

        private static IEnumerator CheckMotdThenShow() {
            var request = UnityWebRequest.Get(MOTD_URL);
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success) {
                ModLogger.Warning($"Failed to fetch MOTD: {request.error}");
                yield break;
            }

            var motdText = request.downloadHandler.text;
            var motdHash = HashMotd(motdText);

            if (motdHash == PlayerPrefs.GetString(MOTD_LAST_SEEN_KEY, ""))
                yield break;

            PlayerPrefs.SetString(MOTD_LAST_SEEN_KEY, motdHash);
            PlayerPrefs.Save();

            var textComponent = CreatePopupWindow();
            if (textComponent != null) {
                textComponent.text = motdText;
                CoroutineRunner.Start(HidePopupAfterDelay());
            }
        }

        private static IEnumerator FetchMOTDInto(TextMeshProUGUI textComponent, string url, bool quitAfter) {
            var request = UnityWebRequest.Get(url);
            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success) {
                textComponent.text = request.downloadHandler.text;
                PlayerPrefs.SetString(MOTD_LAST_SEEN_KEY, HashMotd(request.downloadHandler.text));
                PlayerPrefs.Save();
            } else {
                textComponent.text = "This mod is in pre-alpha development. Please bear this in mind.\n\n" +
                                     "<color=red>Failed to load latest updates.</color>\n\n" +
                                     "Join our <link=\"https://discord.gg/Mxc8uFA8Nv\"><color=#5865F2><u>Discord</u></color></link>!";
                ModLogger.Warning($"Failed to fetch MOTD: {request.error}");
            }

            if (quitAfter) {
                yield return new WaitForSeconds(20f);
                Application.Quit();
            } else {
                CoroutineRunner.Start(HidePopupAfterDelay());
            }
        }

        private static IEnumerator HidePopupAfterDelay() {
            // It's a new message, so leave enough time to read it and click a link.
            yield return new WaitForSeconds(20f);

            if (PopupWindow) {
                PopupWindow.SetActive(false);
                Object.Destroy(PopupWindow);
                PopupWindow = null;
            }
        }

        private static string HashMotd(string text) {
            if (string.IsNullOrEmpty(text)) return "";
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}