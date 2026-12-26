using Tycoon;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class Play : MonoBehaviour
{
    [SerializeField] private GameObject playUiPrefab;
    [SerializeField] private Transform panelPosition;
    [SerializeField] private Button openButton;
    [SerializeField] private string arcadeSceneName = "arcade";

    private GameObject panelRoot;
    private VillagePlayOptions options;
    private VillageManagement village;
    private bool ownsPanel;
    private bool sceneTransitionInProgress;
    private int selectedMapIndex;
    private int selectedPlayerType = 1;
    private int selectedDifficultyIndex = VillageManagement.DefaultArcadeDifficultyIndex;

    private void Awake()
    {
        if (openButton != null)
        {
            openButton.onClick.AddListener(Toggle);
            ButtonPressFeedback.Attach(openButton);
        }
        else
            DeliveryView.BindScaledClick(gameObject, Toggle);
    }

    private void OnEnable()
    {
        VillageManagement.InstanceReady += HandleVillageReady;
        HandleVillageReady(VillageManagement.Instance);
    }

    private void OnDisable()
    {
        VillageManagement.InstanceReady -= HandleVillageReady;
        HandleVillageReady(null);
        ClosePlayMenu();
    }

    private void OnDestroy()
    {
        if (openButton != null)
            openButton.onClick.RemoveListener(Toggle);
        if (ownsPanel && panelRoot != null)
            DeliveryView.Remove(panelRoot);
    }

    public void Toggle()
    {
        if (panelRoot != null && panelRoot.activeSelf)
        {
            if (!DeliveryWindows.OpenedThisFrame(panelRoot))
                ClosePlayMenu();
        }
        else
            OpenPlayMenu();
    }

    public void OpenPlayMenu()
    {
        if (sceneTransitionInProgress || !EnsurePanel())
            return;

        selectedMapIndex = 0;
        HandleVillageReady(VillageManagement.EnsureInstance());
        if (village != null)
        {
            int savedPlayer = village.SelectedArcadePlayerType;
            selectedPlayerType = village.IsArcadePlayerAvailable(savedPlayer) ? savedPlayer : 1;
            selectedDifficultyIndex = village.SelectedArcadeDifficultyIndex;
        }

        RefreshSelection();
        DeliveryWindows.Open(panelRoot);
    }

    public void ClosePlayMenu()
    {
        if (panelRoot != null)
            panelRoot.SetActive(false);
    }

    private bool EnsurePanel()
    {
        if (panelRoot != null)
            return options != null;

        if (playUiPrefab == null)
        {
            Debug.LogWarning("Play: Play UI 프리팹을 등록하세요.", this);
            return false;
        }

        ownsPanel = !playUiPrefab.scene.IsValid();
        panelRoot = DeliveryView.ResolvePanel(playUiPrefab, panelPosition);
        panelRoot.SetActive(false);
        options = panelRoot.GetComponentInChildren<VillagePlayOptions>(true);
        if (options == null)
        {
            Debug.LogWarning("Play UI 프리팹에 VillagePlayOptions가 필요합니다.", this);
            return false;
        }

        options.Bind(panelRoot.transform, SelectPlayer, SelectDifficulty, MoveMap, StartSelectedArcade);
        DeliveryPointer.Bind(panelRoot, (screen, finger) => { });
        DeliveryWindows.Register(panelRoot, ClosePlayMenu, panelRoot.GetComponent<BoxCollider2D>(),
            openButton != null ? openButton.gameObject : gameObject);
        return true;
    }

    private void HandleVillageReady(VillageManagement instance)
    {
        if (village == instance)
            return;
        if (village != null)
            village.SaveDataChanged -= HandleSaveDataChanged;
        village = instance;
        if (village != null)
            village.SaveDataChanged += HandleSaveDataChanged;
        if (panelRoot != null && panelRoot.activeInHierarchy)
            RefreshSelection();
    }

    private void HandleSaveDataChanged(VillageManagement.VillageSaveData data)
    {
        if (panelRoot != null && panelRoot.activeInHierarchy)
            RefreshSelection();
    }

    private void SelectPlayer(int playerType)
    {
        selectedPlayerType = playerType;
        if (village != null && village.IsArcadePlayerAvailable(playerType))
            village.SetSelectedArcadePlayerType(playerType);
        RefreshSelection();
    }

    private void SelectDifficulty(int index)
    {
        selectedDifficultyIndex = index;
        if (village != null)
            village.SetSelectedArcadeDifficultyIndex(index);
        RefreshSelection();
    }

    private void MoveMap(int direction)
    {
        // The slot after the last registered map is the locked preview.
        selectedMapIndex = Mathf.Clamp(selectedMapIndex + direction, 0, options.MapCount);
        RefreshSelection();
    }

    private bool CanStart => village != null && village.IsArcadePlayerAvailable(selectedPlayerType)
        && options.IsMapAvailable(selectedMapIndex);

    private void RefreshSelection()
    {
        options?.ShowSelection(selectedPlayerType, selectedDifficultyIndex, selectedMapIndex, CanStart);
    }

    private void StartSelectedArcade()
    {
        if (sceneTransitionInProgress || !CanStart)
            return;
        if (string.IsNullOrWhiteSpace(arcadeSceneName) || !Application.CanStreamedLevelBeLoaded(arcadeSceneName))
        {
            Debug.LogWarning($"Play scene '{arcadeSceneName}' is not available in Build Settings.", this);
            return;
        }

        sceneTransitionInProgress = true;
        village.FlushPendingSaveNow();
        VillageCameraScroller.ResetActiveToDefaultPosition();
        if (GameData.Instance != null)
            GameData.Instance.PrepareForSceneTransition();

        GameData.SetPendingArcadeSelection(selectedPlayerType, 3, selectedDifficultyIndex);
        ClosePlayMenu();
        SceneManager.LoadSceneAsync(arcadeSceneName, LoadSceneMode.Single);
    }
}
