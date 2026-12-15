using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(RectTransform))]
public class ArcadeScoreDisplay : MonoBehaviour
{
    private const float ScoreRevealDelayAfterBoss = 3f;

    private enum DigitLayoutMode
    {
        SpriteWidth,
        FixedSpacing
    }

    [Tooltip("연결된 Score의 숫자 스프라이트와 간격을 사용하고, SetScore로 받은 값을 표시합니다.")]
    [SerializeField] private ArcadeScoreDisplay digitStyleSource;

    [Header("Digit Sprites (0-9)")]
    [SerializeField] private Sprite[] digitSprites = new Sprite[10];

    [Header("Unit Sprite")]
    [SerializeField] private Sprite unitSprite;
    [Min(0f)] [SerializeField] private float unitGap = 2f;
    [SerializeField] private Vector2 unitOffset = Vector2.zero;

    [Header("Layout")]
    [SerializeField] private DigitLayoutMode layoutMode = DigitLayoutMode.SpriteWidth;
    [Min(0f)] [SerializeField] private float visualGap = 2f;
    [Min(0f)] [SerializeField] private float digitSpacing = 32f;
    [Tooltip("숫자별 추가 간격입니다. 1의 간격을 좁히려면 Element 1에 음수 값을 넣으세요.")]
    [SerializeField] private float[] digitSpacingAdjustments = new float[10];

    private readonly List<Image> digitImages = new List<Image>();
    private Image unitImage;
    private int assignedScore;
    private int displayedScore = -1;
    private float displayedSpacing = -1f;
    private float displayedVisualGap = -1f;
    private DigitLayoutMode displayedLayoutMode;
    private int displayedAdjustmentHash;
    private Sprite displayedUnitSprite;
    private float displayedUnitGap = -1f;
    private Vector2 displayedUnitOffset = new Vector2(float.NaN, float.NaN);
    private CanvasGroup scoreCanvasGroup;
    private float alphaBeforeBoss;
    private bool hiddenForBoss;
    private float bossRevealDelayRemaining;

    private void Awake()
    {
        scoreCanvasGroup = GetComponent<CanvasGroup>();
        if (scoreCanvasGroup == null)
            scoreCanvasGroup = gameObject.AddComponent<CanvasGroup>();
    }

    private void OnEnable()
    {
        displayedScore = -1;
        Refresh();
    }

    private void Update()
    {
        Refresh();
    }

    private void OnDisable()
    {
        RestoreVisibility();
    }

    internal void SetScore(int score)
    {
        assignedScore = score;
        if (isActiveAndEnabled)
            Refresh();
    }

    private void UpdateBossVisibility()
    {
        bool shouldHide = StageManager.Instance != null
            && StageManager.Instance.isActiveAndEnabled
            && StageManager.Instance.HasActiveBoss;
        if (shouldHide)
        {
            bossRevealDelayRemaining = ScoreRevealDelayAfterBoss;
            if (!hiddenForBoss)
            {
                alphaBeforeBoss = scoreCanvasGroup.alpha;
                scoreCanvasGroup.alpha = 0f;
                hiddenForBoss = true;
            }
            return;
        }

        if (!hiddenForBoss || RageTransformFreezeController.ShouldSkipGameplayFrame())
            return;

        bossRevealDelayRemaining -= Time.deltaTime;
        if (bossRevealDelayRemaining <= 0f)
            RestoreVisibility();
    }

    private void RestoreVisibility()
    {
        bossRevealDelayRemaining = 0f;
        if (!hiddenForBoss) return;

        if (scoreCanvasGroup != null)
            scoreCanvasGroup.alpha = alphaBeforeBoss;
        hiddenForBoss = false;
    }

    private void Refresh()
    {
        ArcadeScoreDisplay digitStyle = digitStyleSource;
        int score = assignedScore;
        if (digitStyle == null)
        {
            UpdateBossVisibility();
            if (GameData.Instance == null)
                return;

            score = GameData.Instance.GetRunScore();
            digitStyle = this;
        }

        int adjustmentHash = digitStyle.GetAdjustmentHash();
        if (score == displayedScore
            && digitStyle.layoutMode == displayedLayoutMode
            && Mathf.Approximately(digitStyle.visualGap, displayedVisualGap)
            && Mathf.Approximately(digitStyle.digitSpacing, displayedSpacing)
            && adjustmentHash == displayedAdjustmentHash
            && unitSprite == displayedUnitSprite
            && Mathf.Approximately(unitGap, displayedUnitGap)
            && unitOffset == displayedUnitOffset)
            return;

        displayedScore = score;
        displayedLayoutMode = digitStyle.layoutMode;
        displayedVisualGap = digitStyle.visualGap;
        displayedSpacing = digitStyle.digitSpacing;
        displayedAdjustmentHash = adjustmentHash;
        displayedUnitSprite = unitSprite;
        displayedUnitGap = unitGap;
        displayedUnitOffset = unitOffset;
        DrawNumber(score, digitStyle);
    }

    private void DrawNumber(int value, ArcadeScoreDisplay digitStyle)
    {
        string number = Mathf.Max(0, value).ToString();
        EnsureImageCount(number.Length);
        float rightEdge = PrepareUnitImage();
        Sprite[] sprites = digitStyle.digitSprites;
        float[] spacingAdjustments = digitStyle.digitSpacingAdjustments;

        for (int i = 0; i < digitImages.Count; i++)
        {
            bool used = i < number.Length;
            Image image = digitImages[i];
            image.gameObject.SetActive(used);
            if (!used)
                continue;

            int digit = number[number.Length - 1 - i] - '0';
            image.sprite = sprites != null && digit < sprites.Length
                ? sprites[digit]
                : null;
            image.SetNativeSize();
        }

        for (int i = 0; i < number.Length; i++)
        {
            Image image = digitImages[i];
            image.rectTransform.anchoredPosition = new Vector2(rightEdge, 0f);

            int digit = number[number.Length - 1 - i] - '0';
            float advance = digitStyle.layoutMode == DigitLayoutMode.SpriteWidth
                ? image.rectTransform.rect.width + digitStyle.visualGap
                : digitStyle.digitSpacing;
            if (spacingAdjustments != null && digit < spacingAdjustments.Length)
                advance += spacingAdjustments[digit];

            rightEdge -= Mathf.Max(0f, advance);
        }
    }

    private float PrepareUnitImage()
    {
        if (unitSprite == null)
        {
            if (unitImage != null)
                unitImage.gameObject.SetActive(false);
            return 0f;
        }

        if (unitImage == null)
        {
            GameObject unitObject = CreateImageObject("Unit");
            unitImage = unitObject.GetComponent<Image>();
        }

        unitImage.gameObject.SetActive(true);
        unitImage.sprite = unitSprite;
        unitImage.SetNativeSize();
        unitImage.rectTransform.anchoredPosition = unitOffset;
        return -(unitImage.rectTransform.rect.width + unitGap);
    }

    private int GetAdjustmentHash()
    {
        if (digitSpacingAdjustments == null)
            return 0;

        unchecked
        {
            int hash = 17;
            for (int i = 0; i < digitSpacingAdjustments.Length; i++)
                hash = hash * 31 + digitSpacingAdjustments[i].GetHashCode();
            return hash;
        }
    }

    private void EnsureImageCount(int requiredCount)
    {
        while (digitImages.Count < requiredCount)
        {
            GameObject digitObject = CreateImageObject($"Digit {digitImages.Count}");
            digitImages.Add(digitObject.GetComponent<Image>());
        }
    }

    private GameObject CreateImageObject(string objectName)
    {
        GameObject imageObject = new GameObject(
                objectName,
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image));

        RectTransform imageTransform = imageObject.GetComponent<RectTransform>();
        imageTransform.SetParent(transform, false);
        imageTransform.anchorMin = new Vector2(1f, 0.5f);
        imageTransform.anchorMax = new Vector2(1f, 0.5f);
        imageTransform.pivot = new Vector2(1f, 0.5f);
        imageTransform.localScale = Vector3.one;

        Image image = imageObject.GetComponent<Image>();
        image.raycastTarget = false;
        image.preserveAspect = true;
        return imageObject;
    }
}
