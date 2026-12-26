using Megabonk.BonkWithFriends;
﻿using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Megabonk.BonkWithFriends.UI
{
    [RegisterTypeInIl2Cpp]
    public class TMPLinkHandler : MonoBehaviour
    {
        private TMP_Text textComponent;

        void Awake()
        {
            textComponent = GetComponent<TMP_Text>();
        }

        void Update()
        {
            if (Input.GetMouseButtonDown(0))
            {
                Vector3 mousePosition = Input.mousePosition;
                int linkIndex = TMP_TextUtilities.FindIntersectingLink(textComponent, mousePosition, null);

                if (linkIndex != -1)
                {
                    TMP_LinkInfo linkInfo = textComponent.textInfo.linkInfo[linkIndex];
                    string url = linkInfo.GetLinkID();
                    Application.OpenURL(url);
                }
            }
        }
    }
}