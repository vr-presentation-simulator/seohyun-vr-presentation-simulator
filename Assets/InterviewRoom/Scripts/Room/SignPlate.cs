using TMPro;
using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// 사무실 명판. 흰 앞판 + 색 받침판 + 상단 띠 + 구분선 + 한글(굵은 검정) + 영문(회색).
    /// Inspector에서 문구와 크기를 바꾸면 에디터에서 바로 다시 배치된다.
    /// 루트의 +Z 방향으로 바라보는 사람이 읽을 수 있다 (벽 쪽이 +Z).
    /// </summary>
    [ExecuteAlways]
    public class SignPlate : MonoBehaviour
    {
        [SerializeField] string korean = "면접실";
        [SerializeField] string english = "Interview Room";
        [SerializeField, Min(0.2f)] float width = 0.8f;
        [SerializeField, Min(0.1f)] float height = 0.22f;

        [Header("구성 요소 (프리팹에 연결됨)")]
        [SerializeField] Transform facePlate;
        [SerializeField] Transform backPlate;
        [SerializeField] Transform accentStripe;
        [SerializeField] Transform divider;
        [SerializeField] TMP_Text koreanText;
        [SerializeField] TMP_Text englishText;

        int appliedHash;

        public void Set(string ko, string en, float w, float h)
        {
            korean = ko; english = en; width = w; height = h;
            Apply();
        }

        void OnEnable() => Apply();

        void Update()
        {
            if (!Application.isPlaying && Hash() != appliedHash) Apply();
        }

        int Hash() => (korean, english, width, height).GetHashCode();

        public void Apply()
        {
            float w = width, h = height, pad = h * 0.12f;
            bool hasEnglish = !string.IsNullOrEmpty(english);
            if (facePlate) { facePlate.localPosition = new Vector3(0, 0, 0.006f); facePlate.localScale = new Vector3(w, h, 0.012f); }
            if (backPlate) { backPlate.localPosition = new Vector3(0.012f, -0.012f, 0.016f); backPlate.localScale = new Vector3(w + 0.01f, h + 0.01f, 0.008f); }
            if (accentStripe)
            {
                float sw = w * 0.42f;
                accentStripe.localPosition = new Vector3(w / 2 - sw / 2, h / 2 - h * 0.045f, -0.001f);
                accentStripe.localScale = new Vector3(sw, h * 0.09f, 0.002f);
            }
            if (divider)
            {
                divider.gameObject.SetActive(hasEnglish);
                divider.localPosition = new Vector3(0, -h * 0.09f, -0.001f);
                divider.localScale = new Vector3(w - pad * 2, Mathf.Max(0.003f, h * 0.015f), 0.002f);
            }
            if (koreanText)
            {
                koreanText.gameObject.SetActive(!string.IsNullOrEmpty(korean));   // 비우면 아이콘 전용 명판
                koreanText.text = korean;
                var r = koreanText.rectTransform;
                r.localPosition = new Vector3(0, hasEnglish ? h * 0.14f : 0, -0.002f);
                r.sizeDelta = new Vector2(w - pad * 2, hasEnglish ? h * 0.56f : h * 0.8f);
                koreanText.enableAutoSizing = true; koreanText.fontSizeMin = 0.1f; koreanText.fontSizeMax = 10f;
                koreanText.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (englishText)
            {
                englishText.gameObject.SetActive(hasEnglish);
                englishText.text = english;
                var r = englishText.rectTransform;
                r.localPosition = new Vector3(0, -h * 0.29f, -0.002f);
                r.sizeDelta = new Vector2(w - pad * 2, h * 0.24f);
                englishText.enableAutoSizing = true; englishText.fontSizeMin = 0.1f; englishText.fontSizeMax = 10f;
                englishText.alignment = TextAlignmentOptions.MidlineLeft;
            }
            appliedHash = Hash();
        }
    }
}
