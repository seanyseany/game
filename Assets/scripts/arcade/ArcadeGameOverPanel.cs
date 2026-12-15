using System;
using Tycoon;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class ArcadeGameOverPanel : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    [SerializeField] private BoxCollider2D retryButton;
    [SerializeField] private BoxCollider2D quitButton;
    [SerializeField] private BoxCollider2D oneLifeAddedButton;
    [SerializeField] private Transform energyPosition;
    [SerializeField] private Transform oxygenPosition;
    [SerializeField] private Transform currentScorePosition;
    [SerializeField] private Transform bestScorePosition;

    private const int PanelSortingOrder = 2000;
    private const int TextSortingOrder = 106;

    private Camera viewCamera;
    private Physics2DRaycaster buttonRaycaster;
    private Action retry;
    private Action quit;
    private Action continueWithAd;
    private ButtonPressScale retryScale;
    private ButtonPressScale quitScale;
    private ButtonPressScale continueScale;
    private ButtonPressScale pressedButton;
    private int pressedPointer;
    private GameObject energyLabel;
    private GameObject oxygenLabel;
    private GameObject currentScoreLabel;
    private GameObject bestScoreLabel;

    internal bool HasContinueButton => oneLifeAddedButton != null;

    internal void Bind(Camera camera, Action onRetry, Action onQuit, Action onContinue)
    {
        viewCamera = camera;
        retry = onRetry;
        quit = onQuit;
        continueWithAd = onContinue;
        retryScale = new ButtonPressScale(retryButton.transform);
        quitScale = new ButtonPressScale(quitButton.transform);
        continueScale = new ButtonPressScale(oneLifeAddedButton.transform);
        var sortingGroup = gameObject.AddComponent<SortingGroup>();
        sortingGroup.sortingLayerID = GetComponent<SpriteRenderer>().sortingLayerID;
        sortingGroup.sortingOrder = PanelSortingOrder;

        energyLabel = CreateResultLabel(energyPosition, 0.047f);
        oxygenLabel = CreateResultLabel(oxygenPosition, 0.047f);
        currentScoreLabel = CreateResultLabel(currentScorePosition, 0.066f);
        bestScoreLabel = CreateResultLabel(bestScorePosition, 0.045f);

        if (viewCamera != null)
        {
            buttonRaycaster = viewCamera.gameObject.AddComponent<Physics2DRaycaster>();
            buttonRaycaster.eventMask = (1 << retryButton.gameObject.layer) |
                (1 << quitButton.gameObject.layer) | (1 << oneLifeAddedButton.gameObject.layer);
            buttonRaycaster.enabled = isActiveAndEnabled;
        }
        AlignToCamera();
    }

    private void OnEnable()
    {
        if (buttonRaycaster != null)
            buttonRaycaster.enabled = true;
        AlignToCamera();
    }

    private void OnDisable()
    {
        ReleaseButton();
        if (buttonRaycaster != null)
            buttonRaycaster.enabled = false;
    }

    private void OnApplicationFocus(bool focused) { if (!focused) ReleaseButton(); }

    private void OnDestroy()
    {
        if (buttonRaycaster != null)
            Destroy(buttonRaycaster);
    }

    private void LateUpdate() => AlignToCamera();

    private void AlignToCamera()
    {
        if (viewCamera == null)
            return;

        float distance = viewCamera.nearClipPlane + 1f;
        Vector3 center = viewCamera.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, distance));
        transform.SetPositionAndRotation(center, viewCamera.transform.rotation);
    }

    internal void ShowResult(int energy, int oxygen, int score, int bestScore)
    {
        DeliveryView.SetLabel(energyLabel, $"ENERGY\n{energy}");
        DeliveryView.SetLabel(oxygenLabel, $"O2\n{oxygen}");
        DeliveryView.SetLabel(currentScoreLabel, $"SCORE {score}");
        SetBestScore(bestScore);
    }

    internal void SetBestScore(int bestScore) => DeliveryView.SetLabel(bestScoreLabel, $"BEST {bestScore}");

    private static GameObject CreateResultLabel(Transform position, float characterSize)
    {
        GameObject label = DeliveryView.CreateLabel(position, string.Empty, TextSortingOrder);
        if (label.TryGetComponent(out TextMesh text))
            text.characterSize = characterSize;
        return label;
    }

    internal void SetContinueState(bool visible, bool interactable)
    {
        if (oneLifeAddedButton == null)
            return;

        if (!interactable && pressedButton == continueScale)
            ReleaseButton();
        oneLifeAddedButton.gameObject.SetActive(visible);
        oneLifeAddedButton.enabled = interactable;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || pressedButton != null)
            return;

        GameObject hit = eventData.pointerCurrentRaycast.gameObject;
        if (hit == retryButton.gameObject && retryButton.enabled)
            pressedButton = retryScale;
        else if (hit == quitButton.gameObject && quitButton.enabled)
            pressedButton = quitScale;
        else if (hit == oneLifeAddedButton.gameObject && oneLifeAddedButton.enabled)
            pressedButton = continueScale;

        pressedPointer = eventData.pointerId;
        pressedButton?.Begin();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && pressedPointer == eventData.pointerId)
            ReleaseButton();
    }

    private void ReleaseButton()
    {
        pressedButton?.End();
        pressedButton = null;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        GameObject hit = eventData.pointerCurrentRaycast.gameObject;
        if (eventData.button != PointerEventData.InputButton.Left || hit == null ||
            hit != eventData.pointerPressRaycast.gameObject)
            return;

        if (hit == retryButton.gameObject && retryButton.enabled)
            retry?.Invoke();
        else if (hit == quitButton.gameObject && quitButton.enabled)
            quit?.Invoke();
        else if (hit == oneLifeAddedButton.gameObject && oneLifeAddedButton.enabled)
            continueWithAd?.Invoke();
    }
}
