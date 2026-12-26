using System;
using Tycoon;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class VillagePlayOptions : MonoBehaviour
{
    [Header("Map Options")]
    [SerializeField] private SpriteRenderer mapPreview;
    [SerializeField, Tooltip("왼쪽부터 표시할 맵 이미지입니다. 마지막 맵 다음에는 잠금 이미지가 표시됩니다.")]
    private Sprite[] mapSprites = Array.Empty<Sprite>();
    [SerializeField] private Sprite lockedMapSprite;
    [SerializeField] private Collider2D mapLeftButton;
    [SerializeField] private Collider2D mapRightButton;

    [Header("Player Options")]
    [SerializeField] private Collider2D[] playerPositions = new Collider2D[5];
    [SerializeField] private Transform[] playerButtonArtwork = new Transform[5];
    [SerializeField] private GameObject playerRedLinePrefab;
    [SerializeField] private Sprite[] playerSprites = new Sprite[5];
    [SerializeField] private SpriteRenderer showcase;

    [Header("Level Options")]
    [SerializeField, Tooltip("Element 0 = Easy, 1 = Normal, 2 = Hard.")]
    private Collider2D[] levelPositions = new Collider2D[3];
    [SerializeField] private Transform[] levelButtonArtwork = new Transform[3];
    [SerializeField] private Transform[] levelButtonLabels = new Transform[3];
    [SerializeField] private GameObject levelRedLinePrefab;
    [SerializeField] private Collider2D playButton;

    private GameObject playerRedLine;
    private GameObject levelRedLine;
    private SpriteRenderer playButtonRenderer;
    private Color playButtonColor;

    internal int MapCount => mapSprites.Length;
    internal bool IsMapAvailable(int index) => index >= 0 && index < MapCount && mapSprites[index] != null;

    internal void Bind(Transform panelRoot, Action<int> selectPlayer, Action<int> selectDifficulty,
        Action<int> moveMap, Action start)
    {
        DeliveryView.BindScaledClick(mapLeftButton.gameObject, () => moveMap(-1));
        DeliveryView.BindScaledClick(mapRightButton.gameObject, () => moveMap(1));
        BindPositions(playerPositions, playerButtonArtwork, null, 1, selectPlayer);
        BindPositions(levelPositions, levelButtonArtwork, levelButtonLabels, 0, selectDifficulty);
        if (playButton != null)
        {
            DeliveryView.BindScaledRelease(playButton, this, start);
            playButtonRenderer = playButton.GetComponent<SpriteRenderer>();
            if (playButtonRenderer != null)
                playButtonColor = playButtonRenderer.color;
        }

        playerRedLine = DeliveryView.Spawn(playerRedLinePrefab, panelRoot);
        levelRedLine = DeliveryView.Spawn(levelRedLinePrefab, panelRoot);
    }

    private void OnDisable()
    {
        if (DeliveryRuntime.Current != null)
            DeliveryRuntime.Current.CancelDrag(this);
    }

    internal void ShowSelection(int playerType, int difficultyIndex, int mapIndex, bool canPlay)
    {
        mapPreview.sprite = IsMapAvailable(mapIndex) ? mapSprites[mapIndex] : lockedMapSprite;
        int playerIndex = playerType - 1;
        PlaceRedLine(playerRedLine, playerPositions, playerIndex);
        PlaceRedLine(levelRedLine, levelPositions, difficultyIndex);
        if (showcase != null)
            showcase.sprite = playerIndex >= 0 && playerIndex < playerSprites.Length ? playerSprites[playerIndex] : null;
        if (playButtonRenderer != null)
            playButtonRenderer.color = canPlay ? playButtonColor : new Color(
                playButtonColor.r * 0.55f, playButtonColor.g * 0.55f, playButtonColor.b * 0.55f, playButtonColor.a);
    }

    private static void BindPositions(Collider2D[] positions, Transform[] artwork, Transform[] labels,
        int firstValue, Action<int> select)
    {
        for (int i = 0; i < positions.Length; i++)
        {
            if (positions[i] == null)
                continue;
            int value = firstValue + i;
            Transform visual = i < artwork.Length ? artwork[i] : null;
            Transform label = labels != null && i < labels.Length ? labels[i] : null;
            DeliveryView.BindScaledClick(positions[i].gameObject, () => select(value), visual, label);
        }
    }

    private static void PlaceRedLine(GameObject marker, Collider2D[] positions, int index)
    {
        if (marker == null)
            return;
        Collider2D position = index >= 0 && index < positions.Length ? positions[index] : null;
        marker.SetActive(position != null);
        if (position != null)
            marker.transform.SetPositionAndRotation(position.transform.position, position.transform.rotation);
    }
}
