using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.SceneManagement;

public class GameOverUI : MonoBehaviour
{
    private const string DefaultQuitSceneName = "Village";
    private const string DefaultQuitScenePath = "Assets/Scenes/Village";

    [Header("UI")]
    public GameObject panel;
    [Tooltip("Canvas 아래에 있는 GameplayHUD 오브젝트")]
    public GameObject gameplayHud;
    public TMP_Text gameOverText;  
    public Button retryButton;
    public Button quitButton;
    [SerializeField] private Button adButton;
    private Coroutine continueAdRoutine;

    internal bool SupportsAdContinue => isActiveAndEnabled && panel != null && adButton != null;

    [Header("Score Texts")]
    public TMP_Text cleanScoreText;   // ENERGY
    public TMP_Text o2ScoreText;      // O2
    public TMP_Text runScoreText;     // SCORE
    [SerializeField] private ArcadeScoreDisplay gameplayBestScoreDisplay;
    [SerializeField] private TMP_Text gameOverBestScoreText;
    private int displayedBestScore = -1;

    [Header("Scene")]
    [SerializeField] private string quitSceneName = DefaultQuitSceneName;

    void Awake()
    {
        SetGameOverVisible(false);
        retryButton.onClick.AddListener(OnRetry);
        quitButton.onClick.AddListener(OnQuit);
        if (adButton != null)
            adButton.onClick.AddListener(OnAd);
    }

    private void Start()
    {
        if (GameData.Instance != null)
            RefreshBestScore(GameData.Instance.GetBestScore());
    }

    internal void RefreshBestScore(int bestScore)
    {
        if (displayedBestScore == bestScore)
            return;

        displayedBestScore = bestScore;
        if (gameplayBestScoreDisplay != null)
            gameplayBestScoreDisplay.SetScore(bestScore);
        if (gameOverBestScoreText != null)
            gameOverBestScoreText.text = $"{bestScore}";
    }

    private void SetGameOverVisible(bool visible)
    {
        if (!visible)
            CancelContinueAd();
        if (panel != null)
            panel.SetActive(visible);
        if (gameplayHud != null)
            gameplayHud.SetActive(!visible);
    }

    public void Show()
    {
        GameData data = GameData.Instance;
        SetGameOverVisible(true);
        RefreshAdButton(data);
        RefreshBestScore(data.GetBestScore());

        if (gameOverText != null)
            gameOverText.text = "GAME OVER";

        int clean = data.GetCleanScore();
        int o2 = data.GetO2Score();

        if (cleanScoreText != null)
            cleanScoreText.text = clean.ToString();
        if (o2ScoreText != null)
            o2ScoreText.text = o2.ToString();
        if (runScoreText != null)
            runScoreText.text = $"SCORE: {data.GetRunScore()}";
    }

    private void RefreshAdButton(GameData data)
    {
        if (adButton == null)
            return;

        bool canContinue = data != null && data.CanContinueWithAd;
        adButton.gameObject.SetActive(canContinue);
        adButton.interactable = canContinue && continueAdRoutine == null;
    }

    private void OnAd()
    {
        GameData data = GameData.Instance;
        if (continueAdRoutine != null || data == null || !data.CanContinueWithAd)
            return;

        adButton.interactable = false;
        continueAdRoutine = StartCoroutine(CoShowContinueAd(data));
    }

    private IEnumerator CoShowContinueAd(GameData data)
    {
        // Replace this mock completion with the rewarded-ad completion callback.
        yield return new WaitForSecondsRealtime(0.35f);

        continueAdRoutine = null;
        if (data != null && data.TryContinueWithAd())
            SetGameOverVisible(false);
        RefreshAdButton(data);
    }

    private void CancelContinueAd()
    {
        if (continueAdRoutine == null)
            return;

        StopCoroutine(continueAdRoutine);
        continueAdRoutine = null;
    }

    private void OnDisable() => CancelContinueAd();

    void OnRetry()
    {
        Time.timeScale = 1f;

        SetGameOverVisible(false);

        // ✅ GameData 초기화
        if (GameData.Instance != null)
            GameData.Instance.ResetGame();

        // 하트 UI 리셋
        var bar = FindFirstObjectByType<HealthBarUI>();
        if (bar != null) bar.SetHealth(3);
    }


    void OnQuit()
    {
        Time.timeScale = 1f;
        SetGameOverVisible(false);

        if (GameData.Instance != null)
            GameData.Instance.PrepareForSceneTransition();

        string sceneToLoad = string.IsNullOrWhiteSpace(quitSceneName) ? DefaultQuitSceneName : quitSceneName;
        if (Application.CanStreamedLevelBeLoaded(sceneToLoad))
        {
            SceneManager.LoadScene(sceneToLoad, LoadSceneMode.Single);
            return;
        }

        if (Application.CanStreamedLevelBeLoaded(DefaultQuitScenePath))
        {
            SceneManager.LoadScene(DefaultQuitScenePath, LoadSceneMode.Single);
            return;
        }

        Debug.LogError($"[GameOverUI] Quit target scene could not be loaded. Check Build Settings. name={sceneToLoad}, path={DefaultQuitScenePath}");
    }
}
