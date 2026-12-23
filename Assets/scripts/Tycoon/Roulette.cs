using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Tycoon
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Tycoon/Roulette")]
    public sealed class Roulette : MonoBehaviour
    {
        [Serializable]
        private sealed class Block
        {
            public BoxCollider2D surface;
            public Transform itemPosition;
            public BoxCollider2D downButton;
            public Transform pricePosition;
            public Transform oxygenBonusPosition;

            [NonSerialized] public Vector3 restScale;
            [NonSerialized] public GameObject item;
            [NonSerialized] public GameObject view;
            [NonSerialized] public int oxygenBonus;
            [NonSerialized] public GameObject oxygenBonusView;
            [NonSerialized] public GameObject packingView;
            [NonSerialized] public Vector3 packingViewScale;
            [NonSerialized] public int pairSpinsUntilMatch;
            [NonSerialized] public RouletteBlockGlow glow;
            [NonSerialized] public float glowJoinedAt;
        }

        [Serializable]
        private sealed class BuildingItem
        {
            public GameObject prefab;
            [Tooltip("이 아이템을 생산하는 빌딩과 Box 배달 정보를 가진 기존 Resources 프리팹")]
            public Resources resource;
        }

        [Serializable]
        private sealed class CurrencyItem
        {
            public GameObject prefab;
            public bool oxygen;
            [Min(0)] public int reward;
        }

        private sealed class Card
        {
            public GameObject view;
            public BoxCollider2D collider;
            public GameObject item;
            public int oxygenBonus;
        }

        private enum OwnerPose { Idle, Anticipating, Clapping }

        private const int RegularSlots = 7;
        private const int BlockCount = 3;
        private const int AllBlocks = (1 << BlockCount) - 1;
        private const int PairSpinLimit = 4;
        private const float RevealPulseSeconds = 0.16f;
        private const float GlowLapSeconds = 1.7f;
        private static readonly string[] OwnerIdleTriggers = { "sleep", "snore", "blink" };
        private static readonly string[] OwnerAnticipationTriggers = { "anticipate1", "anticipate2" };

        [Header("가격 · 확률")]
        [SerializeField, Min(0)] private int handleEnergyPrice = 3;
        [SerializeField, Min(0)] private int downEnergyPrice = 1;
        [Tooltip("보관함에 조커가 2개 있으면 조커가 나오지 않습니다. 룰렛판에는 조커가 최대 2개까지 나옵니다.")]
        [SerializeField, Range(0f, 100f)] private float jokerPercent = 5f;
        [Tooltip("전체 회전에서 조커 없이 같은 아이템 3개가 나올 확률입니다. 그 외 회전에는 각 칸에 Joker Percent를 적용합니다.")]
        [SerializeField, Range(0f, 100f)] private float fullSpinMatchPercent = 5f;
        [SerializeField, Min(0f)] private float spinSeconds = 1.5f;
        [SerializeField, Min(0f)] private float spinSecondsExtra1 = 1.7f;
        [SerializeField, Min(0f)] private float spinSecondsExtra2 = 1.9f;

        [Header("아이템")]
        [SerializeField] private BuildingItem[] buildingItems = new BuildingItem[7];
        [SerializeField] private CurrencyItem[] currencyItems = new CurrencyItem[5];
        [SerializeField] private GameObject jokerPrefab;

        [Header("빌딩 아이템 산소 보너스")]
        [SerializeField] private GameObject oxygenBonusIconPrefab;
        [SerializeField, Min(1), Tooltip("보너스가 걸리면 등록된 양수 중 하나를 균등하게 선택합니다.")]
        private int[] oxygenBonusAmounts = { 1, 2, 3 };
        [SerializeField, Min(0.01f), Tooltip("산소 보너스 아이콘 아래에 표시할 숫자의 크기입니다.")]
        private float oxygenBonusDigitScale = 0.85f;

        [Header("룰렛")]
        [SerializeField] private BoxCollider2D handle;
        [SerializeField] private Transform handlePricePosition;
        [SerializeField] private Block[] blocks = new Block[BlockCount];
        [SerializeField] private Sprite[] priceDigits;
        [SerializeField, Min(0.01f)] private float priceDigitScale = 1f;
        [SerializeField] private Transform totalCheckPosition;

        [Header("카드")]
        [SerializeField] private GameObject itemCardPrefab;
        [SerializeField] private BoxCollider2D itemCardSlot;
        [SerializeField] private Transform[] itemCardPositions = new Transform[2];

        [Header("포장")]
        [SerializeField] private GameObject boxPrefab;
        [SerializeField] private Transform boxPosition;
        [SerializeField] private Transform boxBackground;
        [SerializeField] private Transform boxBackgroundStart;
        [SerializeField] private Transform boxBackgroundEnd;

        [Header("조합 안내")]
        [SerializeField] private Transform pairHint;
        [SerializeField] private Transform pairHintStart;
        [SerializeField] private Transform pairHintEnd;

        [Header("오너 · 지붕")]
        [SerializeField] private Animator owner;
        [SerializeField] private Transform roof;
        [SerializeField] private Transform roofStart;
        [SerializeField] private Transform roofEnd;

        private readonly List<GameObject> regularPool = new List<GameObject>(RegularSlots);
        private readonly List<GameObject> availableCurrencies = new List<GameObject>(5);
        private int poolBuildingCount;
        private readonly List<Card> storedCards = new List<Card>(2);
        private readonly GameObject[] pendingItems = new GameObject[BlockCount];
        private readonly int[] pendingOxygenBonuses = new int[BlockCount];
        private BoxIn inventory;
        private GameObject box;
        private DeliveryPointer boxPointer;
        private Vector3 boxScale;
        private Coroutine backgroundMotion;
        private Coroutine pairHintMotion;
        private Coroutine matchGlowRoutine;
        private int matchGlowMask;
        private int alternateGlowMask;
        private float matchGlowStarted;
        private int alternateGlowFirstLap;
        private TMP_Text pairHintLabel;
        private bool pairHintVisible;
        private SpriteRenderer ownerSprite;
        private OwnerPose? ownerPose;
        private Card draggedCard;
        private bool ready;
        private int spinningBlocks;
        private long totalEnergySpent;
        private SpriteNumberLabel totalCheckLabel;
        private bool fullSpinInProgress;
        private bool boxRaised;
        private bool packing;

        private bool Busy => spinningBlocks != 0 || packing || draggedCard != null;
        private bool CanPack => isActiveAndEnabled && boxRaised && backgroundMotion == null && !Busy;
        private bool HasTwoStoredJokers => storedCards.Count == 2 &&
            storedCards[0].item == jokerPrefab && storedCards[1].item == jokerPrefab;

        private void Awake()
        {
            ready = handle != null && itemCardPrefab != null && itemCardPrefab.GetComponent<BoxCollider2D>() != null &&
                FindCardItemPosition(itemCardPrefab.transform) != null && itemCardSlot != null &&
                itemCardPositions.Length == 2 && Array.TrueForAll(itemCardPositions, position => position != null) &&
                boxPrefab != null && boxPosition != null && boxBackground != null && boxBackgroundStart != null &&
                boxBackgroundEnd != null && blocks.Length == BlockCount &&
                Array.TrueForAll(blocks, block => block?.surface != null && block.itemPosition != null && block.downButton != null);
            if (!ready)
            {
                Debug.LogError("Roulette: 룰렛의 블록 3개, 카드 슬롯과 배치 위치, 박스 위치를 연결하세요.", this);
                return;
            }

            DeliveryView.BindScaledRelease(handle, this, () => TrySpin(-1));
            CreatePrice(handlePricePosition, handleEnergyPrice);
            if (totalCheckPosition != null)
            {
                totalCheckLabel = SpriteNumberLabel.Create(totalCheckPosition, priceDigits, priceDigitScale, compact: true)
                    .GetComponent<SpriteNumberLabel>();
                SetTotalEnergySpent(0);
            }
            for (int i = 0; i < blocks.Length; i++)
            {
                int index = i;
                Block block = blocks[index];
                block.restScale = block.surface.transform.localScale;
                DeliveryPointer.Bind(block.surface.gameObject, (screen, finger) => TakeFromBlock(index, screen, finger));
                DeliveryView.BindScaledRelease(block.downButton, this, () => TrySpin(index));
                CreatePrice(block.pricePosition, downEnergyPrice);
                UseUnscaledAnimation(block.surface.gameObject);
            }
            UseUnscaledAnimation(handle.gameObject);
            if (owner != null)
            {
                owner.updateMode = AnimatorUpdateMode.UnscaledTime;
                ownerSprite = owner.GetComponent<SpriteRenderer>();
            }
            ResetBackground();
            if (pairHint != null) pairHintLabel = pairHint.GetComponentInChildren<TMP_Text>(true);
            ResetPairHint();
            box = CreateBox();
            boxScale = box.transform.localScale;
        }

        internal void Show(GameObject opener)
        {
            DeliveryWindows.Register(gameObject, Close, GetComponent<BoxCollider2D>(), opener);
            DeliveryWindows.Open(gameObject);
            if (!ready) return;
            if (roof != null && roofStart != null && roofEnd != null)
            {
                roof.position = roofStart.position;
                StartCoroutine(MoveToMarker(roof, roofEnd));
            }
            DeliveryView.Trigger(handle.gameObject, "steady");
            foreach (Block block in blocks) DeliveryView.Trigger(block.surface.gameObject, "steady");
            DeliveryView.Trigger(box, "box-open");
            CheckMatch();
        }

        internal void Close() => gameObject.SetActive(false);

        private void OnDisable()
        {
            if (!ready) return;
            DeliveryRuntime.Current?.CancelDrag(this);
            StopAllCoroutines();
            ClearPackingViews();
            if (packing && Array.TrueForAll(blocks, block => block.item == null)) SetTotalEnergySpent(0);
            matchGlowRoutine = null;
            matchGlowMask = alternateGlowMask = 0;
            foreach (Block block in blocks) block.glow?.Hide();
            backgroundMotion = null;
            ResetPairHint();
            ownerPose = null;
            if (ownerSprite != null) ownerSprite.sortingOrder = 970;
            if (roof != null && roofStart != null) roof.position = roofStart.position;
            boxRaised = false;
            if (boxPointer != null) boxPointer.enabled = false;

            // A paid spin remains settled if its window closes during the animation.
            RevealPending(AllBlocks);
            foreach (Block block in blocks) block.surface.transform.localScale = block.restScale;
            spinningBlocks = 0;
            fullSpinInProgress = false;
            packing = false;
            if (box != null)
            {
                DeliveryMotion.Reset(box.transform);
                box.transform.localScale = boxScale;
                box.SetActive(true);
            }
            ResetBackground();
        }

        private bool TrySpin(int blockIndex)
        {
            bool useHandle = blockIndex < 0;
            int selection = useHandle ? AllBlocks : 1 << blockIndex;
            if (!ready || packing || draggedCard != null || fullSpinInProgress || (spinningBlocks & selection) != 0)
                return false;
            if (boxRaised && backgroundMotion != null) return false;

            if (ResolveInventory()?.IsFull == true)
            {
                DeliveryMotion.ShakeInsufficientEnergy(handle.transform);
                return false;
            }
            if (!useHandle && Array.TrueForAll(blocks, block => block.item == null))
                return false;
            if (!BuildPool(out poolBuildingCount)) return false;

            VillageManagement village = VillageManagement.Instance;
            int cost = useHandle ? handleEnergyPrice : downEnergyPrice;
            if (cost > 0)
            {
                if (village == null || !village.TrySpendEnergy(cost)) return false;
                SetTotalEnergySpent(totalEnergySpent + cost);
            }

            spinningBlocks |= selection;
            fullSpinInProgress = useHandle;
            SetBoxRaised(false);
            if (useHandle)
            {
                foreach (Block block in blocks) block.pairSpinsUntilMatch = 0;
                DrawFullSpinItems();
                for (int i = 0; i < pendingItems.Length; i++)
                    pendingOxygenBonuses[i] = DrawOxygenBonus(pendingItems[i], poolBuildingCount);
            }
            else
            {
                GameObject item = DrawDownSpinItem(blockIndex);
                pendingItems[blockIndex] = item;
                pendingOxygenBonuses[blockIndex] = DrawOxygenBonus(item, poolBuildingCount);
            }

            RefreshBoardFeedback();
            StartCoroutine(useHandle ? SpinAll() : SpinBlock(blockIndex, spinSeconds));
            return true;
        }

        private bool BuildPool(out int buildingCount)
        {
            regularPool.Clear();
            foreach (BuildingItem item in buildingItems)
            {
                if (item?.prefab != null && item.prefab != jokerPrefab && item.resource != null &&
                    !regularPool.Contains(item.prefab) && DeliveryView.HasReadyBuilding(item.resource.BuildingPrefab))
                    regularPool.Add(item.prefab);
            }

            buildingCount = regularPool.Count;
            if (regularPool.Count > RegularSlots)
                regularPool.RemoveRange(RegularSlots, regularPool.Count - RegularSlots);
            if (buildingCount > 0 && buildingCount < RegularSlots)
            {
                int first = UnityEngine.Random.Range(0, buildingCount);
                regularPool.Add(regularPool[first]);
                if (regularPool.Count < RegularSlots)
                {
                    // Share the two extra slots between distinct types whenever possible.
                    int second = buildingCount == 1 ? first : (first + UnityEngine.Random.Range(1, buildingCount)) % buildingCount;
                    regularPool.Add(regularPool[second]);
                }
            }

            availableCurrencies.Clear();
            foreach (CurrencyItem item in currencyItems)
                if (item?.prefab != null && item.prefab != jokerPrefab && !availableCurrencies.Contains(item.prefab))
                    availableCurrencies.Add(item.prefab);
            if (regularPool.Count < RegularSlots && availableCurrencies.Count == 0) return false;
            while (regularPool.Count < RegularSlots)
                regularPool.Add(availableCurrencies[UnityEngine.Random.Range(0, availableCurrencies.Count)]);
            return jokerPrefab != null;
        }

        private int DrawOxygenBonus(GameObject item, int buildingCount)
        {
            if (buildingCount < 5 || item == null || item == jokerPrefab || oxygenBonusAmounts == null ||
                !Array.Exists(buildingItems, entry => entry?.prefab == item && entry.resource != null)) return 0;

            int chance = (Math.Min(buildingCount, RegularSlots) - 4) * 10;
            if (UnityEngine.Random.Range(0, 100) >= chance) return 0;

            int count = 0;
            foreach (int amount in oxygenBonusAmounts)
                if (amount > 0) count++;
            if (count == 0) return 0;

            int index = UnityEngine.Random.Range(0, count);
            foreach (int amount in oxygenBonusAmounts)
                if (amount > 0 && index-- == 0) return amount;
            return 0;
        }

        private void DrawFullSpinItems()
        {
            if (fullSpinMatchPercent >= 100f || UnityEngine.Random.value * 100f < fullSpinMatchPercent)
            {
                Array.Fill(pendingItems, DrawRegularItem());
                return;
            }

            bool allowJoker = !HasTwoStoredJokers;
            for (int i = 0; i < pendingItems.Length; i++)
                pendingItems[i] = DrawItem(allowJoker);

            GameObject first = pendingItems[0];
            if (pendingItems[1] != first || pendingItems[2] != first) return;

            // Break accidental triples at a random position so no slot is biased against Jokers.
            int replacementIndex = UnityEngine.Random.Range(0, pendingItems.Length);
            pendingItems[replacementIndex] = DrawOtherRegularItem(first) ?? (allowJoker ? jokerPrefab : first);
        }

        private GameObject DrawOtherRegularItem(GameObject excluded)
        {
            int alternativeCount = 0;
            foreach (GameObject item in regularPool)
                if (item != excluded) alternativeCount++;

            if (alternativeCount > 0)
            {
                int selectedAlternative = UnityEngine.Random.Range(0, alternativeCount);
                foreach (GameObject item in regularPool)
                {
                    if (item != excluded && selectedAlternative-- == 0) return item;
                }
            }

            // The seven seats can all contain the same currency.
            int currencyIndex = availableCurrencies.IndexOf(excluded);
            int count = availableCurrencies.Count - (currencyIndex >= 0 ? 1 : 0);
            if (count == 0) return null;
            int index = UnityEngine.Random.Range(0, count);
            return availableCurrencies[currencyIndex >= 0 && index >= currencyIndex ? index + 1 : index];
        }

        private GameObject DrawDownSpinItem(int blockIndex)
        {
            Block block = blocks[blockIndex];
            GameObject pair = GetPairItem(blockIndex);
            if (pair == null || pair == jokerPrefab)
            {
                block.pairSpinsUntilMatch = 0;
                return DrawItem(!HasTwoStoredJokers && !HasTwoOtherJokers(blockIndex));
            }

            if (block.pairSpinsUntilMatch == 0)
                block.pairSpinsUntilMatch = UnityEngine.Random.Range(1, PairSpinLimit + 1);
            if (--block.pairSpinsUntilMatch == 0) return pair;

            // Neither the matching item nor a Joker can finish the set before its selected spin.
            GameObject miss = DrawOtherRegularItem(pair);
            if (miss != null) return miss;
            block.pairSpinsUntilMatch = 0;
            return pair;
        }

        private GameObject DrawRegularItem() => regularPool[UnityEngine.Random.Range(0, regularPool.Count)];

        private GameObject DrawItem(bool allowJoker)
        {
            if (allowJoker && (jokerPercent >= 100f || UnityEngine.Random.value * 100f < jokerPercent))
                return jokerPrefab;
            return DrawRegularItem();
        }

        private bool HasTwoOtherJokers(int index)
        {
            // Other spins can have a result before their animation finishes.
            for (int i = 0; i < blocks.Length; i++)
                if (i != index && (pendingItems[i] ?? blocks[i].item) != jokerPrefab) return false;
            return true;
        }

        private GameObject GetPairItem(int rollingIndex)
        {
            int firstIndex = (rollingIndex + 1) % BlockCount;
            int secondIndex = (rollingIndex + 2) % BlockCount;
            if (pendingItems[firstIndex] != null || pendingItems[secondIndex] != null) return null;
            GameObject first = blocks[firstIndex].item;
            GameObject second = blocks[secondIndex].item;
            if (first == null || second == null) return null;
            if (first == jokerPrefab) return second;
            return second == jokerPrefab || first == second ? first : null;
        }

        private IEnumerator SpinAll()
        {
            while (backgroundMotion != null) yield return null;
            float[] durations = { spinSeconds, spinSecondsExtra1, spinSecondsExtra2 };
            for (int i = durations.Length - 1; i > 0; i--)
            {
                int other = UnityEngine.Random.Range(0, i + 1);
                (durations[i], durations[other]) = (durations[other], durations[i]);
            }

            DeliveryView.Trigger(handle.gameObject, "move");
            for (int i = 0; i < blocks.Length; i++)
                StartCoroutine(SpinBlock(i, durations[i]));

            float handleSeconds = Mathf.Min(0.384f, Mathf.Max(spinSeconds, Mathf.Max(spinSecondsExtra1, spinSecondsExtra2)));
            float started = Time.unscaledTime;
            while (Time.unscaledTime - started < handleSeconds) yield return null;
            DeliveryView.Trigger(handle.gameObject, "steady");
        }

        private IEnumerator SpinBlock(int blockIndex, float seconds)
        {
            while (backgroundMotion != null) yield return null;
            Block block = blocks[blockIndex];
            SetBlock(block, null);
            DeliveryView.Trigger(block.surface.gameObject, "move");

            float started = Time.unscaledTime;
            while (Time.unscaledTime - started < seconds) yield return null;

            int selection = 1 << blockIndex;
            RevealPending(selection);
            DeliveryView.Trigger(block.surface.gameObject, "steady");

            for (float elapsed = 0f; elapsed < RevealPulseSeconds; elapsed += Time.unscaledDeltaTime)
            {
                float scale = Mathf.Lerp(1.05f, 1f, elapsed / RevealPulseSeconds);
                block.surface.transform.localScale = ScaleXY(block.restScale, scale);
                yield return null;
            }
            block.surface.transform.localScale = block.restScale;
            spinningBlocks &= ~selection;
            if (spinningBlocks == 0) fullSpinInProgress = false;
            CheckMatch();
        }

        private void RevealPending(int selection)
        {
            for (int i = 0; i < blocks.Length; i++)
            {
                if ((selection & (1 << i)) == 0 || pendingItems[i] == null) continue;
                // A second Joker may have been stored while this slot was spinning.
                if (pendingItems[i] == jokerPrefab && HasTwoStoredJokers)
                {
                    pendingItems[i] = DrawRegularItem();
                    pendingOxygenBonuses[i] = DrawOxygenBonus(pendingItems[i], poolBuildingCount);
                }
                SetBlock(blocks[i], pendingItems[i], pendingOxygenBonuses[i]);
                pendingItems[i] = null;
                pendingOxygenBonuses[i] = 0;
            }
            RefreshBoardFeedback();
        }

        private void SetBlock(Block block, GameObject item, int oxygenBonus = 0)
        {
            if (block.item != item)
                foreach (Block other in blocks)
                    if (other != block) other.pairSpinsUntilMatch = 0;

            DeliveryView.Remove(block.view);
            DeliveryView.Remove(block.oxygenBonusView);
            block.item = item;
            block.view = SpawnItem(item, block.itemPosition);
            block.oxygenBonus = item != null ? oxygenBonus : 0;
            block.oxygenBonusView = SpawnOxygenBonus(block.oxygenBonusPosition, block.oxygenBonus);
        }

        private GameObject SpawnItem(GameObject prefab, Transform anchor)
        {
            GameObject view = DeliveryView.Spawn(prefab, anchor);
            if (view == null) return null;
            // An item is display art here, even if its asset contains optional physics.
            foreach (Collider2D collider in view.GetComponentsInChildren<Collider2D>()) collider.enabled = false;
            foreach (Collider collider in view.GetComponentsInChildren<Collider>()) collider.enabled = false;

            CurrencyItem currency = Array.Find(currencyItems, item => item?.prefab == prefab);
            if (currency != null && currency.reward > 0)
            {
                SpriteNumberLabel number = CreatePrice(view.transform, currency.reward);
                number.transform.localPosition = new Vector3(0f, -0.48f, 0f);
            }
            return view;
        }

        private GameObject SpawnOxygenBonus(Transform position, int amount)
        {
            if (amount <= 0) return null;
            GameObject icon = DeliveryView.Spawn(oxygenBonusIconPrefab, position);
            if (icon == null) return null;
            icon.transform.localScale = ScaleXY(icon.transform.localScale, 0.48f);
            float iconBottom = -0.47f;
            if (icon.TryGetComponent(out SpriteRenderer renderer))
            {
                renderer.sortingOrder = 1100;
                iconBottom = renderer.localBounds.min.y;
            }
            float digitScale = Mathf.Max(0.01f, oxygenBonusDigitScale);
            GameObject number = SpriteNumberLabel.Create(icon.transform, priceDigits, digitScale, compact: true);
            number.transform.localPosition = new Vector3(0f, iconBottom - 0.005f - 0.225f * digitScale, 0f);
            number.GetComponent<SpriteNumberLabel>().SetValue(amount.ToString());
            return icon;
        }

        private void TakeFromBlock(int index, Vector2 screen, int finger)
        {
            Block block = blocks[index];
            if (draggedCard != null || pendingItems[index] != null || block.item == null || !Contains(block.surface, screen)) return;

            GameObject view = DeliveryView.Spawn(itemCardPrefab, transform);
            Transform position = FindCardItemPosition(view.transform);
            Card card = new Card
            {
                view = view, collider = view.GetComponent<BoxCollider2D>(), item = block.item, oxygenBonus = block.oxygenBonus
            };
            SpawnItem(card.item, position);
            GameObject bonus = SpawnOxygenBonus(view.transform, card.oxygenBonus);
            if (bonus != null) bonus.transform.localPosition = new Vector3(0.43f, 0.4f, 0f);
            DeliveryPointer.Bind(view, (point, id) => TakeFromSlot(card, point, id));

            SetBlockViewVisible(block, false);
            if (!BeginCardDrag(card, screen, finger, (_, cancelled) =>
            {
                if (!cancelled && storedCards.Count < itemCardPositions.Length && Overlaps(card.collider, itemCardSlot))
                {
                    SetBlock(block, null);
                    storedCards.Add(card);
                    PlaceStoredCards();
                }
                else
                {
                    DeliveryView.Remove(card.view);
                    SetBlockViewVisible(block, true);
                }
            }))
            {
                DeliveryView.Remove(card.view);
                SetBlockViewVisible(block, true);
            }
        }

        private static void SetBlockViewVisible(Block block, bool visible)
        {
            block.view.SetActive(visible);
            if (block.oxygenBonusView != null) block.oxygenBonusView.SetActive(visible);
        }

        private void TakeFromSlot(Card card, Vector2 screen, int finger)
        {
            if (draggedCard != null || !storedCards.Contains(card) || !Contains(card.collider, screen)) return;
            BeginCardDrag(card, screen, finger, (release, cancelled) =>
            {
                Block target = cancelled ? null : FindDropBlock(card, release);
                if (target != null)
                {
                    SetBlock(target, card.item, card.oxygenBonus);
                    storedCards.Remove(card);
                    DeliveryView.Remove(card.view);
                }
                PlaceStoredCards();
            });
        }

        private bool BeginCardDrag(Card card, Vector2 screen, int finger, Action<Vector2, bool> finish)
        {
            Transform view = card.view.transform;
            Vector3 scale = view.localScale;
            SpriteRenderer[] renderers = view.GetComponentsInChildren<SpriteRenderer>();
            const int dragSortingOffset = 2000;
            bool captured = DeliveryRuntime.Ensure().BeginDrag(this, screen, finger, point => DeliveryView.MoveToScreen(view, point),
                (release, cancelled) =>
                {
                    draggedCard = null;
                    view.localScale = scale;
                    foreach (SpriteRenderer renderer in renderers) renderer.sortingOrder -= dragSortingOffset;
                    if (!cancelled) DeliveryView.MoveToScreen(view, release);
                    finish(release, cancelled);
                    CheckMatch();
                });
            if (!captured) return false;
            draggedCard = card;
            view.localScale = ScaleXY(scale, 1.1f);
            foreach (SpriteRenderer renderer in renderers) renderer.sortingOrder += dragSortingOffset;
            return true;
        }

        private void PlaceStoredCards()
        {
            for (int i = 0; i < storedCards.Count; i++)
            {
                Transform view = storedCards[i].view.transform;
                view.position = itemCardPositions[i].position;
                view.rotation = itemCardPositions[i].rotation;
            }
        }

        private Block FindDropBlock(Card card, Vector2 screen)
        {
            Block hit = null;
            bool onSurface = false;
            float hitDistance = float.PositiveInfinity;
            int overlap = -1;
            float overlapDistance = float.PositiveInfinity;
            for (int i = 0; i < blocks.Length; i++)
            {
                Block block = blocks[i];
                if (!Overlaps(card.collider, block.surface)) continue;

                // Adjacent surfaces overlap. Resolve all direct hits before using the card edge.
                float distance = (card.view.transform.position - block.surface.transform.position).sqrMagnitude;
                if (Contains(block.surface, screen))
                {
                    onSurface = true;
                    if (distance >= hitDistance || !CanDropCard(card, i)) continue;
                    hit = block;
                    hitDistance = distance;
                }
                else if (distance < overlapDistance)
                {
                    overlap = i;
                    overlapDistance = distance;
                }
            }
            if (onSurface) return hit;
            return overlap >= 0 && CanDropCard(card, overlap) ? blocks[overlap] : null;
        }

        private bool CanDropCard(Card card, int index)
        {
            if (pendingItems[index] != null || blocks[index].item == card.item) return false;
            return card.item != jokerPrefab || !HasTwoOtherJokers(index);
        }

        private void CheckMatch()
        {
            if (!isActiveAndEnabled) return;
            if (!Busy) SetBoxRaised(GetMatch() != null);
            RefreshBoardFeedback();
        }

        private void TryPack()
        {
            if (!CanPack) return;
            GameObject item = GetMatch();
            if (item == null) return;

            packing = true;
            BuildingItem building = Array.Find(buildingItems, entry => entry?.prefab == item);
            if (building?.resource != null && !TryStoreBox(building.resource, GetPackingOxygenBonus()))
            {
                packing = false;
                if (inventory != null && inventory.IsFull) DeliveryMotion.ShakeInsufficientEnergy(handle.transform);
                else DeliveryMotion.ShakeBlockedPack(box.transform);
                return;
            }

            boxPointer.enabled = false;
            PlayOwnerPose(OwnerPose.Clapping);
            CurrencyItem currency = Array.Find(currencyItems, entry => entry?.prefab == item);
            VillageManagement village = VillageManagement.Instance;
            if (currency != null && village != null && currency.reward > 0)
            {
                if (currency.oxygen) village.AddOxygen(currency.reward);
                else village.AddEnergy(currency.reward);
            }

            foreach (Block block in blocks)
            {
                block.packingView = block.view;
                if (block.packingView != null) block.packingViewScale = block.packingView.transform.localScale;
                block.view = null;
                SetBlock(block, null);
            }
            RefreshBoardFeedback();
            StartCoroutine(Pack());
        }

        private GameObject GetMatch()
        {
            GameObject matchingItem = null;
            foreach (Block block in blocks)
            {
                GameObject item = block.item;
                if (item == null) return null;
                if (item == jokerPrefab) continue;
                if (matchingItem != null && item != matchingItem) return null;
                matchingItem = item;
            }
            return matchingItem;
        }

        private BoxIn ResolveInventory()
        {
            if (inventory == null)
            {
                foreach (Box button in FindObjectsByType<Box>(FindObjectsSortMode.None))
                {
                    inventory = button.EnsurePanel();
                    if (inventory != null) break;
                }
            }
            return inventory;
        }

        private long GetPackingOxygenBonus()
        {
            long bonus = 0;
            foreach (Block block in blocks) bonus += block.oxygenBonus;
            return bonus;
        }

        private bool TryStoreBox(Resources resource, long oxygenBonus)
        {
            BoxIn destinationInventory = ResolveInventory();
            Building destination = resource.BuildingPrefab;
            if (destination == null || destinationInventory == null || !destinationInventory.TryReserve(out object token))
                return false;
            ReceiptData receipt = new ReceiptData(new[] { new ReceiptData.Line
            {
                resourceId = resource.ResourceId,
                buildingId = destination.BuildingId,
                quantity = BlockCount,
                receiptPhotoPrefab = resource.ReceiptPhotoPrefab
            }});
            if (destinationInventory.CommitReservation(token, receipt, oxygenBonus)) return true;
            destinationInventory.ReleaseReservation(token);
            return false;
        }

        private IEnumerator Pack()
        {
            DeliveryMotion.Reset(box.transform);
            DeliveryView.Trigger(box, "pack");
            const float itemGrowSeconds = 0.075f;
            const float itemShrinkSeconds = 0.165f;
            for (float elapsed = 0f; elapsed < itemGrowSeconds; elapsed += Time.unscaledDeltaTime)
            {
                ScalePackingViews(Mathf.SmoothStep(1f, 1.1f, elapsed / itemGrowSeconds));
                yield return null;
            }
            for (float elapsed = 0f; elapsed < itemShrinkSeconds; elapsed += Time.unscaledDeltaTime)
            {
                ScalePackingViews(Mathf.SmoothStep(1.1f, 0f, elapsed / itemShrinkSeconds));
                yield return null;
            }
            ClearPackingViews();
            SetTotalEnergySpent(0);

            const float shrinkSeconds = 0.22f;
            for (float elapsed = 0f; elapsed < shrinkSeconds; elapsed += Time.unscaledDeltaTime)
            {
                box.transform.localScale = boxScale * (1f - elapsed / shrinkSeconds);
                yield return null;
            }

            box.SetActive(false);
            yield return null;
            DeliveryView.Remove(box);
            box = CreateBox();
            DeliveryView.Trigger(box, "box-open");
            yield return new WaitForSecondsRealtime(0.35f);
            yield return MoveToMarker(boxBackground, boxBackgroundStart);
            boxRaised = false;
            packing = false;
            CheckMatch();
        }

        private void ScalePackingViews(float multiplier)
        {
            foreach (Block block in blocks)
                if (block.packingView != null)
                    block.packingView.transform.localScale = ScaleXY(block.packingViewScale, multiplier);
        }

        private void ClearPackingViews()
        {
            foreach (Block block in blocks)
            {
                DeliveryView.Remove(block.packingView);
                block.packingView = null;
            }
        }

        private GameObject CreateBox()
        {
            GameObject view = DeliveryView.Spawn(boxPrefab, boxPosition);
            UseUnscaledAnimation(view);
            DeliveryPointer.Bind(view, (screen, finger) =>
            {
                if (!CanPack) return;
                DeliveryRuntime.Ensure().BeginDrag(this, screen, finger, null, (release, cancelled) =>
                {
                    if (!cancelled && view == box && DeliveryView.Contains(view, release)) TryPack();
                });
            });
            boxPointer = view.GetComponent<DeliveryPointer>();
            boxPointer.enabled = false;
            return view;
        }

        private void SetBoxRaised(bool raised)
        {
            if (boxRaised == raised) return;
            boxRaised = raised;
            boxPointer.enabled = false;
            if (backgroundMotion != null) StopCoroutine(backgroundMotion);
            backgroundMotion = StartCoroutine(AnimateBackground(raised ? boxBackgroundEnd : boxBackgroundStart));
        }

        private IEnumerator AnimateBackground(Transform destination)
        {
            yield return MoveToMarker(boxBackground, destination);
            backgroundMotion = null;
            boxPointer.enabled = boxRaised;
            RefreshBoardFeedback();
        }

        private void RefreshBoardFeedback()
        {
            if (!isActiveAndEnabled) return;
            int firstPair = 0;
            int secondPair = 0;
            for (int i = blocks.Length - 1; i >= 0; i--)
            {
                if (GetPairItem(i) == null) continue;
                int pair = AllBlocks & ~(1 << i);
                if (firstPair == 0) firstPair = pair;
                else if (secondPair == 0) secondPair = pair;
                else
                {
                    firstPair = AllBlocks;
                    secondPair = 0;
                }
            }
            bool hasPair = firstPair != 0;
            SetMatchGlow(firstPair, secondPair);

            if (!packing)
            {
                if (hasPair) PlayOwnerPose(OwnerPose.Anticipating);
                // Keep the current pose while individual spins temporarily hide their items.
                else if (fullSpinInProgress || Array.TrueForAll(pendingItems, item => item == null))
                    PlayOwnerPose(OwnerPose.Idle);
            }

            RefreshPairHint(hasPair);
        }

        private void SetMatchGlow(int firstPair, int secondPair)
        {
            if (matchGlowMask == firstPair && alternateGlowMask == secondPair) return;
            if (matchGlowRoutine == null) matchGlowStarted = Time.unscaledTime;
            int lap = Mathf.FloorToInt((Time.unscaledTime - matchGlowStarted) / GlowLapSeconds);
            int previousPair = GetVisibleGlowMask(lap);
            matchGlowMask = firstPair;
            alternateGlowMask = secondPair;
            alternateGlowFirstLap = secondPair != 0 && previousPair == secondPair ? lap - 1 : lap;
            if (firstPair != 0 && matchGlowRoutine == null) matchGlowRoutine = StartCoroutine(AnimateMatchGlow());
        }

        private int GetVisibleGlowMask(int lap)
        {
            return alternateGlowMask != 0 && (lap - alternateGlowFirstLap) % 2 != 0 ? alternateGlowMask : matchGlowMask;
        }

        private IEnumerator AnimateMatchGlow()
        {
            int previousLap = -1;
            int showing = 0;
            while (true)
            {
                float now = Time.unscaledTime;
                float elapsedLaps = (now - matchGlowStarted) / GlowLapSeconds;
                int lap = Mathf.FloorToInt(elapsedLaps);
                float lapProgress = elapsedLaps - lap;
                int visible = GetVisibleGlowMask(lap);
                int newlyShowing = visible & ~showing;
                // A light that is already moving finishes its current lap.
                showing = lap == previousLap ? showing | visible : visible;
                previousLap = lap;
                for (int i = 0; i < blocks.Length; i++)
                {
                    Block block = blocks[i];
                    int bit = 1 << i;
                    if ((showing & bit) == 0)
                    {
                        block.glow?.Hide();
                        continue;
                    }
                    if ((newlyShowing & bit) != 0) block.glowJoinedAt = now;
                    block.glow ??= new RouletteBlockGlow(block.surface);
                    block.glow.Render(lapProgress, (now - block.glowJoinedAt) / GlowLapSeconds);
                }
                if (showing == 0) break;
                yield return null;
            }
            matchGlowRoutine = null;
        }

        private void RefreshPairHint(bool hasPair)
        {
            if (pairHint == null || pairHintStart == null || pairHintEnd == null) return;
            bool boxVisible = boxRaised || backgroundMotion != null || packing;
            bool show = hasPair && !boxVisible && !fullSpinInProgress;
            if (pairHintLabel != null && (show || boxVisible))
                pairHintLabel.gameObject.SetActive(show);
            if (pairHintVisible == show) return;

            pairHintVisible = show;
            if (pairHintMotion != null) StopCoroutine(pairHintMotion);
            if (show) pairHint.gameObject.SetActive(true);
            pairHintMotion = StartCoroutine(AnimatePairHint(show));
        }

        private IEnumerator AnimatePairHint(bool show)
        {
            yield return MoveToMarker(pairHint, show ? pairHintEnd : pairHintStart);
            if (!show) pairHint.gameObject.SetActive(false);
            pairHintMotion = null;
        }

        private void PlayOwnerPose(OwnerPose pose)
        {
            if (owner == null || !owner.isActiveAndEnabled || ownerPose == pose) return;
            ownerPose = pose;
            if (ownerSprite != null) ownerSprite.sortingOrder = pose == OwnerPose.Idle ? 970 : 990;
            if (owner.runtimeAnimatorController == null) return;

            string trigger;
            switch (pose)
            {
                case OwnerPose.Anticipating:
                    trigger = OwnerAnticipationTriggers[UnityEngine.Random.Range(0, OwnerAnticipationTriggers.Length)];
                    break;
                case OwnerPose.Clapping:
                    trigger = "clap";
                    break;
                default:
                    trigger = OwnerIdleTriggers[UnityEngine.Random.Range(0, OwnerIdleTriggers.Length)];
                    break;
            }

            bool found = false;
            foreach (AnimatorControllerParameter parameter in owner.parameters)
            {
                if (parameter.type != AnimatorControllerParameterType.Trigger) continue;
                owner.ResetTrigger(parameter.nameHash);
                found |= parameter.name == trigger;
            }
            if (found) owner.SetTrigger(trigger);
        }

        private void ResetPairHint()
        {
            pairHintMotion = null;
            pairHintVisible = false;
            if (pairHint == null) return;
            if (pairHintStart != null) pairHint.position = pairHintStart.position;
            pairHint.gameObject.SetActive(false);
        }

        private static IEnumerator MoveToMarker(Transform moving, Transform destination)
        {
            const float seconds = 0.3f;
            Transform parent = moving.parent;
            Vector3 start = moving.localPosition;
            for (float elapsed = 0f; elapsed < seconds; elapsed += Time.unscaledDeltaTime)
            {
                Vector3 end = parent != null ? parent.InverseTransformPoint(destination.position) : destination.position;
                moving.localPosition = Vector3.Lerp(start, end, Mathf.SmoothStep(0f, 1f, elapsed / seconds));
                yield return null;
            }
            moving.position = destination.position;
        }

        private void ResetBackground() => boxBackground.position = boxBackgroundStart.position;

        private void SetTotalEnergySpent(long value)
        {
            totalEnergySpent = value;
            if (totalCheckLabel != null) totalCheckLabel.SetValue(value.ToString());
        }

        private SpriteNumberLabel CreatePrice(Transform position, int value)
        {
            if (position == null) return null;
            SpriteNumberLabel label = SpriteNumberLabel.Create(position, priceDigits, priceDigitScale)
                .GetComponent<SpriteNumberLabel>();
            label.SetValue(value.ToString());
            foreach (SpriteRenderer renderer in label.GetComponentsInChildren<SpriteRenderer>()) renderer.sortingOrder = 1100;
            return label;
        }

        private static Transform FindCardItemPosition(Transform card)
        {
            foreach (Transform child in card)
                if (string.Equals(child.name.Trim(), "item pos", StringComparison.OrdinalIgnoreCase)) return child;
            return null;
        }

        private static void UseUnscaledAnimation(GameObject target)
        {
            if (target.TryGetComponent(out Animator animator)) animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        }

        private static Vector3 ScaleXY(Vector3 scale, float multiplier) => new Vector3(scale.x * multiplier, scale.y * multiplier, scale.z);

        private static bool Contains(BoxCollider2D collider, Vector2 screen)
        {
            Transform box = collider.transform;
            Vector2 point = box.InverseTransformPoint(DeliveryView.WorldPoint(screen, box.position.z));
            Vector2 offset = point - collider.offset;
            Vector2 half = collider.size * 0.5f;
            return Mathf.Abs(offset.x) <= half.x && Mathf.Abs(offset.y) <= half.y;
        }

        private static bool Overlaps(BoxCollider2D card, BoxCollider2D target)
        {
            // The authored rectangles stay axis-aligned within the roulette panel,
            // so test their current transforms even on the same frame as release.
            Transform surface = target.transform;
            Vector2 center = surface.InverseTransformPoint(card.transform.TransformPoint(card.offset));
            Vector2 scale = surface.InverseTransformVector(card.transform.TransformVector(card.size));
            Vector2 offset = center - target.offset;
            Vector2 half = (target.size + new Vector2(Mathf.Abs(scale.x), Mathf.Abs(scale.y))) * 0.5f;
            return Mathf.Abs(offset.x) <= half.x && Mathf.Abs(offset.y) <= half.y;
        }
    }
}
