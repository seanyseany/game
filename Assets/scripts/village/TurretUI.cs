using TMPro;
using Tycoon;
using UnityEngine;
using UnityEngine.UI;

public class TurretUI : MonoBehaviour
{
    private const float UnitsPerPixel = 0.005f;
    private const float ScreenPadding = 12f;
    private const float ShakeDuration = 0.25f;
    private const float OpenDuration = 0.16f;
    private const float CloseDuration = 0.12f;
    public static TurretUI Instance { get; private set; }

    [SerializeField] private GameObject panel;
    [Header("O2 Price")]
    [SerializeField] private TMP_FontAsset priceFont;
    [SerializeField, Min(1f)] private float priceFontSize = 34f;
    [SerializeField] private Color priceColor = Color.white;

    private BaseTurret boundTurret;
    private Canvas controls;
    private BoxCollider2D boundary;
    private Button ammo100Button;
    private TMP_Text ammo100Text;
    private int displayedPrice = -1;
    private double shakeStartedAt = double.NegativeInfinity;
    private Vector3 fullScale;
    private Vector2 fullHalfSize;
    private float visibility;
    private bool closing;

    public static TurretUI EnsureInstance()
    {
        if (Instance != null) return Instance;
        TurretUI existing = FindFirstObjectByType<TurretUI>();
        return existing != null ? existing : new GameObject("TurretUI").AddComponent<TurretUI>();
    }

    private void Awake()
    {
        Instance = this;
        if (panel != null) panel.SetActive(false);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (panel != null) Destroy(panel);
    }

    private void LateUpdate()
    {
        if (panel == null || !panel.activeSelf) return;
        if (!closing && boundTurret == null) Close();
        if (closing || visibility < 1f)
        {
            float duration = closing ? CloseDuration : OpenDuration;
            SetVisibility(Mathf.MoveTowards(visibility, closing ? 0f : 1f, Time.unscaledDeltaTime / duration));
            if (closing && visibility == 0f) panel.SetActive(false);
        }
        if (!closing) Refresh();
    }

    private void SetVisibility(float value)
    {
        visibility = value;
        float scale = 1f - (1f - value) * (1f - value);
        // Avoid a singular transform on the world-space canvas and its collider.
        panel.transform.localScale = fullScale * Mathf.Max(0.01f, scale);
    }

    public void Open(TurretImplementation implementation, BaseTurret turret)
    {
        if (turret == null) return;
        if (controls == null) BuildControls();
        boundTurret = turret;
        closing = false;
        if (!panel.activeSelf) SetVisibility(isActiveAndEnabled ? 0f : 1f);
        boundary.enabled = true;
        ammo100Button.targetGraphic.raycastTarget = true;
        shakeStartedAt = double.NegativeInfinity;
        controls.worldCamera = Camera.main;
        DeliveryWindows.Open(panel);
        Refresh();
    }

    public void Close()
    {
        if (panel == null || !panel.activeSelf || closing) return;
        closing = true;
        boundTurret = null;
        ammo100Button.interactable = false;
        ammo100Button.targetGraphic.raycastTarget = false;
        boundary.enabled = false;
        if (!isActiveAndEnabled || visibility == 0f) panel.SetActive(false);
    }

    public void Refresh()
    {
        if (boundTurret == null) return;
        ammo100Text.font = priceFont != null ? priceFont : TMP_Settings.defaultFontAsset;
        ammo100Text.fontSize = priceFontSize;
        ammo100Text.color = priceColor;
        int price = boundTurret.GetFullAmmoRefillPrice();
        if (displayedPrice != price)
        {
            ammo100Text.text = $"O2 <size=90%>{price}</size>";
            displayedPrice = price;
        }
        // A full turret can still show the panel. Low oxygen still allows tap feedback.
        ammo100Button.interactable = VillageManagement.Instance != null && boundTurret.CanRefillPercent(100);
        UpdatePanelPosition();
    }

    private void BuyFullRefill()
    {
        if (boundTurret == null) return;
        if (boundTurret.TryBuyAmmoPercent(100))
        {
            Close();
            return;
        }

        if (VillageManagement.Instance != null &&
            VillageManagement.Instance.CurrentOxygen < boundTurret.GetFullAmmoRefillPrice())
            shakeStartedAt = Time.unscaledTimeAsDouble;
        Refresh();
    }

    private void BuildControls()
    {
        if (panel == null)
        {
            panel = new GameObject("TurretManagementPanel");
            panel.SetActive(false);
        }

        var surface = new GameObject("Full Refill", typeof(RectTransform), typeof(Canvas),
            typeof(GraphicRaycaster), typeof(Image), typeof(Button));
        controls = surface.GetComponent<Canvas>();
        controls.renderMode = RenderMode.WorldSpace;
        controls.sortingOrder = 570;
        var rect = (RectTransform)surface.transform;
        rect.SetParent(panel.transform, false);
        rect.localScale = Vector3.one * UnitsPerPixel;

        // Cover the entire authored button, including the static bullet and price.
        var artwork = panel.transform.Find("button")?.GetComponent<SpriteRenderer>();
        var image = surface.GetComponent<Image>();
        if (artwork != null)
        {
            Bounds bounds = artwork.localBounds;
            rect.position = artwork.transform.TransformPoint(bounds.center);
            Vector3 size = Vector3.Scale(bounds.size, artwork.transform.localScale);
            rect.sizeDelta = new Vector2(Mathf.Abs(size.x), Mathf.Abs(size.y)) / UnitsPerPixel;
            image.color = Color.clear;
        }
        else
        {
            rect.sizeDelta = new Vector2(260f, 90f);
            image.color = new Color32(255, 218, 184, 255);
        }

        ammo100Button = surface.GetComponent<Button>();
        ammo100Button.targetGraphic = image;
        ammo100Button.transition = Selectable.Transition.None;
        ammo100Button.onClick.AddListener(BuyFullRefill);

        ammo100Text = new GameObject("O2 Price", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        ammo100Text.rectTransform.SetParent(rect, false);
        ammo100Text.rectTransform.sizeDelta = new Vector2(200f, 60f);
        ammo100Text.alignment = TextAlignmentOptions.Center;
        ammo100Text.textWrappingMode = TextWrappingModes.NoWrap;
        ammo100Text.raycastTarget = false;
        Transform textPosition = panel.transform.Find("txt pos");
        if (textPosition != null)
            ammo100Text.rectTransform.position = textPosition.position;

        boundary = surface.AddComponent<BoxCollider2D>();
        boundary.isTrigger = true;
        boundary.size = rect.sizeDelta;
        fullScale = panel.transform.localScale;
        // Place the panel using its final size so it grows around a stable center.
        fullHalfSize = Vector2.Scale(boundary.size, boundary.transform.lossyScale) * 0.5f;
        DeliveryWindows.Register(panel, Close, boundary);
    }

    private void UpdatePanelPosition()
    {
        Transform anchor = boundTurret is Turret turret ? turret.UiAnchor : boundTurret.transform;
        Vector3 point = anchor.position;
        Vector2 half = fullHalfSize;
        // Align the near edge with the anchor so the panel clears the turret artwork.
        float turretX = boundTurret.transform.position.x;
        point.x += Mathf.Sign(point.x - turretX) * half.x;
        float progress = (float)(Time.unscaledTimeAsDouble - shakeStartedAt) / ShakeDuration;
        float shake = progress < 1f ? half.x * 0.1f * Mathf.Cos(progress * 4f * Mathf.PI) * (1f - progress) : 0f;
        Camera cameraRef = controls.worldCamera;
        if (cameraRef != null)
        {
            Vector2 padding = Vector2.one * ScreenPadding;
            Vector3 min = DeliveryView.WorldPoint(cameraRef.pixelRect.min + padding, point.z, cameraRef);
            Vector3 max = DeliveryView.WorldPoint(cameraRef.pixelRect.max - padding, point.z, cameraRef);
            if (point.x + half.x > max.x || point.x - half.x < min.x)
                point.x = 2f * turretX - point.x;
            point.x = Mathf.Clamp(point.x + shake, min.x + half.x, max.x - half.x);
            point.y = Mathf.Clamp(point.y, min.y + half.y, max.y - half.y);
        }
        else point.x += shake;
        panel.transform.position += point - boundary.transform.position;
    }
}
