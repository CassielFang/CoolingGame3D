using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 卡牌的拿起 / 拖动 / 放下 / 翻面，支持「整摞拿起」。
///
/// 核心规则：点中一张牌时，**所有压在它上面的牌一起被拿起**，保持相对位置。
/// 这样就不需要"精确定位下面那张"的射线，也避免薄片之间争抢碰撞——
/// 桌游里拿起一摞牌本来就是这样。
///
/// 项目用的是 Input System package，不能用 UnityEngine.Input，所以这里
/// 走 UnityEngine.InputSystem.Mouse 自己打射线，不依赖 OnMouseDown 消息。
///
/// 拿起时同时禁用 Collider：否则牌贴着桌面被抬起，物理会把"穿透"往竖直方向
/// 解算，表现就是牌被弹飞。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(Collider))]
public class CardInteract : MonoBehaviour
{
    /// <summary>
    /// 桌面可用区域（只限制 XZ）：卡牌拖放只能落在这个矩形里。
    /// 由 TableInteraction 在 Initialize 时按 Inspector 里配的区域下发。
    /// </summary>
    public static Bounds PlayArea = new Bounds(
        Vector3.zero, new Vector3(100f, 1f, 100f));

    [Tooltip("拿起后整摞悬停在桌面上方多高。")]
    [SerializeField] private float hoverHeight = 0.06f;

    [Tooltip("跟随鼠标的平滑系数。越大越跟手。")]
    [SerializeField] private float followSpeed = 20f;

    [Tooltip("翻面耗时（秒）。")]
    [SerializeField] private float flipDuration = 0.22f;

    [Tooltip("拿起瞬间先抬离桌面这么多，避免和桌面穿插。")]
    [SerializeField] private float liftClearance = 0.006f;

    [Tooltip("射线最远距离。")]
    [SerializeField] private float rayDistance = 50f;

    [Tooltip("翻面时绕自身哪根轴转 180°。卡平放在桌上，应绕横轴（X）翻，才会露出背面。")]
    [SerializeField] private Vector3 flipEuler = new Vector3(180f, 0f, 0f);

    [Tooltip("按下后移动超过这么多像素才算拖拽。低于它算单击，不会把牌抓起来。")]
    [SerializeField] private float dragThreshold = 6f;

    private bool _pressing;
    private Vector2 _pressPosition;


    private Camera _cam;
    private Rigidbody _rb;
    private Collider _col;

    /// <summary>被拿起的整摞：卡牌 + 它相对主牌的偏移。</summary>
    private readonly List<(CardInteract card, Vector3 offset)> _stack = new();

    private bool _dragging;
    private Vector3 _grabOffset;
    private Vector3 _targetPos;

    private bool _flipping;
    private Quaternion _flipFrom;
    private Quaternion _flipTo;

    private Collider Col => _col != null ? _col : (_col = GetComponent<Collider>());

    private Rigidbody Rb => _rb != null ? _rb : (_rb = GetComponent<Rigidbody>());

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _col = GetComponent<Collider>();
        _cam = Camera.main;
    }

    /// <summary>
    /// 由场景里的 <see cref="TableConfig"/> 调用，把手感参数写进来。
    /// 编辑模式下也能立刻生效（TableConfig 在 OnValidate 里调用）。
    /// </summary>
    public void ApplyConfig(float hover, float follow, float lift, float flip)
    {
        hoverHeight = hover;
        followSpeed = follow;
        liftClearance = lift;
        flipDuration = flip;
    }

    private void Update()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null)
        {
            return;
        }

        if (_cam == null)
        {
            _cam = Camera.main;
            if (_cam == null)
            {
                return;
            }
        }

        Vector2 screenPos = mouse.position.ReadValue();

        if (!_dragging && !_flipping && mouse.leftButton.wasPressedThisFrame)
        {
            // 射线可能同时穿过上面那张的透明齿孔打到下面那张。
            // 统一取"最上面那张"作为被点中的牌，避免点上面却选中下面。
            if (PickTopmost(screenPos) == this)
            {
                // 先只记下按下位置：移动超过阈值才真的抓牌，
                // 否则单击（配合 TableInteraction 选中卡牌）会把牌抬起来。
                _pressing = true;
                _pressPosition = screenPos;
            }
        }
        else if (_pressing && !_dragging && mouse.leftButton.isPressed)
        {
            if ((screenPos - _pressPosition).sqrMagnitude >= dragThreshold * dragThreshold)
            {
                _pressing = false;
                TryGrab(_pressPosition);
            }
        }
        else if (_dragging)
        {
            if (mouse.leftButton.wasReleasedThisFrame)
            {
                Drop();
            }
            else
            {
                DragTo(screenPos);
            }
        }

        if (_pressing && mouse.leftButton.wasReleasedThisFrame)
        {
            _pressing = false;
        }

        if (!_dragging && !_flipping && mouse.rightButton.wasPressedThisFrame)
        {
            if (RayHitsMe(screenPos))
            {
                StartCoroutine(FlipRoutine());
            }
        }
    }

    /// <summary>点中自己后，把"自己 + 压在上面的牌"整摞拿起来。</summary>
    private void TryGrab(Vector2 screenPos)
    {
        // 注意：这里不再做射线检查。Update 已经用 PickTopmost 判断过
        // "这一帧点中的是我"，再查一次反而会因为"被别的牌挡住"而失败——
        // 完全重合的一摞里，下面那张永远点不到。
        if (_cam == null)
        {
            _cam = Camera.main;
            if (_cam == null)
            {
                return;
            }
        }

        _dragging = true;

        // 收集整摞：从自己出发，广度优先地把"压在上面的牌"一路找下去。
        // 必须做传递闭包——三张牌阶梯式叠放时，最上面那张可能只和最下面那张
        // 间接相连（A 压 B，B 压 C，但 A 和 C 在水平方向不重叠），
        // 只查一层就会漏掉 C。
        _stack.Clear();
        _stack.Add((this, Vector3.zero));

        var others = FindObjectsByType<CardInteract>(FindObjectsInactive.Exclude);
        var visited = new HashSet<CardInteract> { this };
        var frontier = new Queue<CardInteract>();
        frontier.Enqueue(this);

        while (frontier.Count > 0)
        {
            CardInteract current = frontier.Dequeue();
            Collider currentCol = current.Col;
            if (currentCol == null)
            {
                continue;
            }

            Bounds curBounds = currentCol.bounds;

            foreach (CardInteract other in others)
            {
                if (visited.Contains(other))
                {
                    continue;
                }

                Collider otherCol = other.Col;
                if (otherCol == null)
                {
                    continue;
                }

                Bounds theirs = otherCol.bounds;

                // 包围盒相交就算叠在一起（原始判定）
                bool overlapXZ =
                    curBounds.min.x < theirs.max.x && curBounds.max.x > theirs.min.x &&
                    curBounds.min.z < theirs.max.z && curBounds.max.z > theirs.min.z;
                if (!overlapXZ)
                {
                    continue;
                }

                // 只收"压在当前这张上面"的。
                // 卡牌是往上叠的：拿起一张时，压在它上面的会跟着一起走，
                // 压在它下面的绝不带走。
                // 容差放宽到 4mm：两张牌贴得很近（只差几毫米）时，
                // 严格的 1e-4 会漏掉上面那张，剩下的牌就被物理挤开、出现穿模。
                if (theirs.center.y <= curBounds.center.y + 0.004f)
                {
                    continue;
                }

                visited.Add(other);
                _stack.Add((other, Vector3.zero));
                frontier.Enqueue(other);
            }
        }

        // 由低到高排序，方便按顺序落回
        _stack.Sort((a, b) =>
            a.card.transform.position.y.CompareTo(b.card.transform.position.y));

        // 记录每张相对主牌的偏移，抬起后保持这个形态
        Vector3 basePos = transform.position;
        for (int i = 0; i < _stack.Count; i++)
        {
            CardInteract card = _stack[i].card;
            _stack[i] = (card, card.transform.position - basePos);
            card.BeginLift();
        }

        // 抬离桌面，再交给平滑跟随
        transform.position = new Vector3(basePos.x, basePos.y + liftClearance, basePos.z);

        // 抬起时也同步一次物理，避免这一帧物理还按旧位置算
        Physics.SyncTransforms();

        Ray ray = _cam.ScreenPointToRay(screenPos);
        Vector3 hit;
        if (DeskPlane(ray, hoverHeight, out hit))
        {
            _grabOffset = transform.position - hit;
            _grabOffset.y = 0f;
            _targetPos = hit + _grabOffset;
            _targetPos.y = hoverHeight;
        }
        else
        {
            _targetPos = new Vector3(basePos.x, hoverHeight, basePos.z);
        }
    }

    private void DragTo(Vector2 screenPos)
    {
        Ray ray = _cam.ScreenPointToRay(screenPos);
        Vector3 hit;
        if (DeskPlane(ray, hoverHeight, out hit))
        {
            _targetPos = hit + _grabOffset;
            _targetPos.y = hoverHeight;

            // 拖拽过程中就把目标点卡在桌面区域内，松手才 clamp 会显得"能拖出去"
            _targetPos.x = Mathf.Clamp(_targetPos.x, PlayArea.min.x, PlayArea.max.x);
            _targetPos.z = Mathf.Clamp(_targetPos.z, PlayArea.min.z, PlayArea.max.z);
        }

        Vector3 next = Vector3.Lerp(
            transform.position, _targetPos, Time.deltaTime * followSpeed);
        transform.position = next;

        // 整摞跟着走，保持相对位置
        for (int i = 1; i < _stack.Count; i++)
        {
            _stack[i].card.transform.position = next + _stack[i].offset;
        }
    }

    private void Drop()
    {
        _dragging = false;

        Vector3 basePos = transform.position;

        // 限制在桌面可用区域内（区域由 TableInteraction 下发）
        basePos.x = Mathf.Clamp(basePos.x, PlayArea.min.x, PlayArea.max.x);
        basePos.z = Mathf.Clamp(basePos.z, PlayArea.min.z, PlayArea.max.z);

        // 落点处如果已经压着别的牌，就落在它上面，而不是钻进它下面
        basePos.y = liftClearance;
        Collider[] belowHits = Physics.OverlapBox(
            new Vector3(basePos.x, 0.08f, basePos.z),
            new Vector3(0.12f, 0.07f, 0.14f),
            Quaternion.identity,
            ~0,
            QueryTriggerInteraction.Ignore);

        foreach (Collider hit in belowHits)
        {
            if (hit == null || hit == Col)
            {
                continue;
            }

            if (hit.GetComponentInParent<CardInteract>() == null)
            {
                continue;
            }

            basePos.y = Mathf.Max(basePos.y, hit.bounds.max.y + 0.002f);
        }

        for (int i = 0; i < _stack.Count; i++)
        {
            CardInteract card = _stack[i].card;
            Vector3 target = basePos + _stack[i].offset;

            // 每张之间留一点竖直间隙，防止共面 z-fighting
            target.y += i * 0.002f;

            // 从属卡也要卡在区域内（主牌 clamp 了，偏移可能把从属卡带出去）
            target.x = Mathf.Clamp(target.x, PlayArea.min.x, PlayArea.max.x);
            target.z = Mathf.Clamp(target.z, PlayArea.min.z, PlayArea.max.z);

            card.transform.position = target;
            // 朝向不在这里改：正反面由 CardView/翻转逻辑管，硬设 identity 会把背面卡翻正

            card.EndLift();
        }

        // 直接改 transform 不会立刻同步给物理引擎，不同步就会在落地瞬间抖一下
        Physics.SyncTransforms();

        _stack.Clear();
    }

    /// <summary>
    /// 吸附到桌面网格。网格越小越自由、越大越整齐；
    /// 0.05 约等于卡牌宽度的 18%，拖过去会明显"咔"一下对齐。
    /// </summary>
    private void BeginLift()
    {
        // 幂等：已经在抬起状态就直接返回。
        // 同一帧里多个实例的 Update 都可能触发收集，同一张牌被调两次
        // 就会出现"给 kinematic 刚体设速度"的报错。
        if (Rb.isKinematic)
        {
            return;
        }

        // 顺序很重要：先清速度，再切 kinematic。
        Rb.linearVelocity = Vector3.zero;
        Rb.angularVelocity = Vector3.zero;
        Rb.isKinematic = true;
        Rb.useGravity = false;
        Col.enabled = false;
    }

    private void EndLift()
    {
        Col.enabled = true;
        Rb.isKinematic = false;
        Rb.useGravity = true;
        Rb.linearVelocity = Vector3.zero;
        Rb.angularVelocity = Vector3.zero;
    }

    private IEnumerator FlipRoutine()
    {
        // 翻转期间必须锁住物理：否则物理刚体和这里的 Slerp 抢旋转，卡会抖。
        // 抬起时（拖拽中）本来就是 kinematic，直接沿用。
        bool restorePhysics = !Rb.isKinematic;
        if (restorePhysics)
        {
            Rb.linearVelocity = Vector3.zero;
            Rb.angularVelocity = Vector3.zero;
            Rb.isKinematic = true;
            Rb.useGravity = false;
        }

        _flipping = true;
        _flipFrom = transform.rotation;
        _flipTo = _flipFrom * Quaternion.Euler(flipEuler);

        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime / flipDuration;
            transform.rotation = Quaternion.Slerp(
                _flipFrom, _flipTo, Mathf.SmoothStep(0f, 1f, t));
            yield return null;
        }

        transform.rotation = _flipTo;
        _flipping = false;

        if (restorePhysics)
        {
            Rb.isKinematic = false;
            Rb.useGravity = true;
            Rb.linearVelocity = Vector3.zero;
            Rb.angularVelocity = Vector3.zero;
        }
    }

    /// <summary>
    /// 找出射线命中范围内**位置最高**的那张牌。
    ///
    /// 这里不能用 Physics.Raycast 取最近——胶片框的齿孔在视觉上是空的，
    /// 但物理凸包是实心的，两种算法会给出不同的"最近"结果。
    /// 直接取 y 最大的那张，和人的直觉一致：点到的就是看得见的最上面那张。
    /// </summary>
    private CardInteract PickTopmost(Vector2 screenPos)
    {
        if (_cam == null)
        {
            _cam = Camera.main;
            if (_cam == null)
            {
                return null;
            }
        }

        Ray ray = _cam.ScreenPointToRay(screenPos);
        RaycastHit[] hits = Physics.RaycastAll(ray, rayDistance);
        CardInteract best = null;
        float bestY = float.MinValue;

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null)
            {
                continue;
            }

            var other = hit.collider.GetComponent<CardInteract>();
            if (other == null)
            {
                continue;
            }

            float y = other.transform.position.y;
            if (y > bestY)
            {
                bestY = y;
                best = other;
            }
        }

        return best;
    }

    private bool RayHitsMe(Vector2 screenPos)
    {
        return PickTopmost(screenPos) == this;
    }

    private static bool DeskPlane(Ray ray, float y, out Vector3 hit)
    {
        hit = Vector3.zero;
        if (Mathf.Abs(ray.direction.y) < 1e-5f)
        {
            return false;
        }

        float distance = (y - ray.origin.y) / ray.direction.y;
        if (distance < 0f)
        {
            return false;
        }

        hit = ray.origin + ray.direction * distance;
        return true;
    }

    /// <summary>把卡牌放回桌面（外部调用）。</summary>
    public void ResetToDesk()
    {
        _dragging = false;
        EndLift();
    }
}
