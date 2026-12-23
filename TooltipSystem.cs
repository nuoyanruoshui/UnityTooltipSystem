using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
namespace NuoYan.TooltipSystem
{
    /// <summary>
    /// 提示来源的公共标识，供 ITooltipView.Show 透传使用，不承载创建逻辑。
    /// </summary>
    public interface ITooltipProviderBase : IPointerEnterHandler,IPointerExitHandler
    {
    }

    /// <summary>
    /// 同步创建 View 的提示来源。
    /// </summary>
    public interface ITooltipProvider : ITooltipProviderBase
    {
        ITooltipView CreateView();
    }

    /// <summary>
    /// 异步创建 View 的提示来源（例如需要等待资源加载）。
    /// </summary>
    public interface IAsyncTooltipProvider : ITooltipProviderBase
    {
        UniTask<ITooltipView> CreateViewAsync(CancellationToken cancellationToken = default);
    }
    /// <summary>
    /// Tooltip抽象类 同步创建
    /// </summary>
    public abstract class AbstractTooltipProvider : MonoBehaviour, ITooltipProvider
    {
        public abstract ITooltipView CreateView();
    
        public virtual void OnPointerEnter(PointerEventData eventData) => TooltipSystem.Instance.Show(this);
    
        public virtual void OnPointerExit(PointerEventData eventData) => TooltipSystem.Instance.Hide(this);
    }
    /// <summary>
    /// Tooltip抽象类 异步创建
    /// </summary>
    public abstract class AbstractAsyncTooltipProvider : MonoBehaviour, IAsyncTooltipProvider
    {
        public abstract UniTask<ITooltipView> CreateViewAsync(CancellationToken cancellationToken = default);
        public virtual void OnPointerEnter(PointerEventData eventData) => TooltipSystem.Instance.Show(this);
    
        public virtual void OnPointerExit(PointerEventData eventData) => TooltipSystem.Instance.Hide(this);
    }
    public interface ITooltipView
    {
        /// <summary>
        /// 是否总是跟随鼠标位置 True: 总是跟随鼠标位置  False: 只有在鼠标进入一刻跟随鼠标位置
        /// </summary> 
        bool AlwaysFollowPoint { get; }
        void Show(ITooltipProviderBase provider);
        void Hide();
    }
    public class TooltipSystem : MonoBehaviour
    {
        private static TooltipSystem m_Instance;
        public static TooltipSystem Instance
        {
            get
            {
                if (m_Instance == null)
                {
                    m_Instance = UnityEngine.Object.FindFirstObjectByType<TooltipSystem>();
                    if (m_Instance == null)
                    {
                        m_Instance = new GameObject("TooltipSystem").AddComponent<TooltipSystem>();
                        DontDestroyOnLoad(m_Instance.gameObject);
                    }
                    else if (m_Instance.transform.parent == null)
                    {
                        DontDestroyOnLoad(m_Instance.gameObject);
                    }
                }
                return m_Instance;
            }
        }
        private ITooltipProviderBase m_Provider;
        private ITooltipView m_View;
        private ITooltipProviderBase m_PendingProvider;
        private CancellationTokenSource m_ShowCts;
        private Transform m_Container;
        private Canvas m_Canvas;
        /// <summary>提示面板与屏幕边缘的最小留白（像素）。</summary>
        [SerializeField]
        private float m_ScreenMargin = 8f;
        public void Show(ITooltipProviderBase provider)
        {

            if (provider == null)
            {
                Debug.LogWarning("TooltipSystem.Show: provider 为空。");
                return;
            }
            switch (provider)
            {
                case ITooltipProvider p:
                    Show(p);
                    break;
                case IAsyncTooltipProvider ap:
                    Show(ap);
                    break;
                default:
                    Debug.LogWarning("TooltipSystem.Show: provider 类型不正确。");
                    break;
            }
        }
        public void Show(ITooltipProvider provider)
        {
            if (provider == null)
            {
                Debug.LogWarning("TooltipSystem.Show: provider 为空。");
                return;
            }
            EnsureRoot();
            // 先收起旧提示并取消尚未完成的创建请求，避免连续 Show 时旧 View 泄漏
            Hide();
            ShowViewSync(provider);
        }
        public void Show(IAsyncTooltipProvider provider)
        {
            if (provider == null)
            {
                Debug.LogWarning("TooltipSystem.Show: provider 为空。");
                return;
            }
            EnsureRoot();
            Hide();
            var cts = new CancellationTokenSource();
            m_ShowCts = cts;
            m_PendingProvider = provider;
            ShowViewAsync(provider, cts).Forget();
        }
        private void ShowViewSync(ITooltipProvider provider)
        {
            ITooltipView view = null;
            try
            {
                view = provider.CreateView();
                if (view == null)
                {
                    Debug.LogWarning("TooltipSystem.Show: CreateView 返回空。");
                    return;
                }
                if (!AttachAndShow(view, provider))
                {
                    ReleaseView(view);
                    return;
                }
                m_Provider = provider;
                m_View = view;
            }
            catch (Exception e)
            {
                ReleaseView(view);
                Debug.LogError($"TooltipSystem.Show: 创建或显示提示失败: {e}");
            }
        }
        private async UniTaskVoid ShowViewAsync(IAsyncTooltipProvider provider, CancellationTokenSource cts)
        {
            ITooltipView view = null;
            try
            {
                CancellationToken token = cts.Token;
                view = await provider.CreateViewAsync(token);
                // 加载期间已被取消/被新的 Show 顶替/系统已销毁：归还视图，不显示
                if (token.IsCancellationRequested || !ReferenceEquals(m_ShowCts, cts))
                {
                    ReleaseView(view);
                    return;
                }
                if (this == null)
                {
                    ReleaseView(view);
                    return;
                }
                if (view == null)
                {
                    Debug.LogWarning("TooltipSystem.Show: CreateViewAsync 返回空。");
                    return;
                }
                if (!AttachAndShow(view, provider))
                {
                    ReleaseView(view);
                    return;
                }
                if (token.IsCancellationRequested || !ReferenceEquals(m_ShowCts, cts) || this == null)
                {
                    ReleaseView(view);
                    return;
                }
                m_Provider = provider;
                m_View = view;
                m_PendingProvider = null;
            }
            catch (OperationCanceledException)
            {
                ReleaseView(view);
            }
            catch (Exception e)
            {
                ReleaseView(view);
                Debug.LogError($"TooltipSystem.Show: 创建或显示提示失败: {e}");
            }
            finally
            {
                if (ReferenceEquals(m_ShowCts, cts))
                {
                    m_ShowCts = null;
                    m_PendingProvider = null;
                }
                cts.Dispose();
            }
        }
        /// <summary>
        /// 挂到提示容器、显示并定位。失败返回 false，由调用方负责归还 View。
        /// </summary>
        private bool AttachAndShow(ITooltipView view, ITooltipProviderBase provider)
        {
            if (view is Component cmp)
            {
                if (cmp == null)
                {
                    return false;
                }
                cmp.transform.SetParent(m_Container, false);
                PositionView(cmp);
                if (cmp.TryGetComponent<CanvasGroup>(out var grp))
                {
                    grp.alpha = 1;
                    grp.interactable = false;
                    grp.blocksRaycasts = false;
                }
                else
                {
                    var grp2 = cmp.gameObject.AddComponent<CanvasGroup>();
                    grp2.alpha = 1;
                    grp2.interactable = false;
                    grp2.blocksRaycasts = false;
                }
                view.Show(provider);
                PositionView(cmp);
            }
            else
            {
                view.Show(provider);
            }
            return true;
        }
        private static void ReleaseView(ITooltipView view)
        {
            if (view == null)
            {
                return;
            }
            try
            {
                view.Hide();
            }
            catch (Exception e)
            {
                Debug.LogError($"TooltipSystem: 归还提示视图失败: {e}");
            }
        }
        private void EnsureRoot()
        {
            if (m_Canvas == null)
            {
                m_Canvas = this.GetComponent<Canvas>();
                if (m_Canvas == null)
                {
                    m_Canvas = this.gameObject.AddComponent<Canvas>();
                }
                m_Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                m_Canvas.sortingOrder = 10000;
            }
            if (m_Container == null)
            {
                m_Container = new GameObject("TooltipContainer", typeof(RectTransform)).transform;
                m_Container.SetParent(m_Canvas.transform, false);
            }
        }
        public void Update()
        {
            if (m_View == null) return;
            if (m_View is Component cmp)
            {
                if (cmp == null)
                {
                    // 对象已被销毁
                    m_View = null;
                    m_Provider = null;
                    return;
                }
                // 视图自行隐藏（例如没有可展示的数据）时立即收尾，避免残留空提示
                if (cmp.gameObject.activeSelf == false)
                {
                    Hide();
                    return;
                }
                if (!m_View.AlwaysFollowPoint) return;
                PositionView(cmp);
            }
        }
        /// <summary>
        /// 将提示框定位在鼠标处，并限制其实际渲染范围不超出屏幕。
        /// 可见内容可能超出根节点的 rect（例如布局子节点），所以按全部激活的子节点求包围盒。
        /// </summary>
        private void PositionView(Component view)
        {
            Vector2 screenPoint = Input.mousePosition;
            RectTransform rect = view.transform as RectTransform;
            if (rect == null)
            {
                view.transform.position = new Vector3(screenPoint.x, screenPoint.y, view.transform.position.z);
                return;
            }

            // Overlay 画布没有相机，按 Unity 约定传 null
            Camera cam = m_Canvas == null || m_Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : m_Canvas.worldCamera;

            // 先落到鼠标处，再基于实际渲染范围纠偏
            if (rect.parent is RectTransform parentRect
                && RectTransformUtility.ScreenPointToWorldPointInRectangle(parentRect, screenPoint, cam, out Vector3 worldPoint))
            {
                rect.position = worldPoint;
            }
            else
            {
                rect.position = new Vector3(screenPoint.x, screenPoint.y, rect.position.z);
            }

            // 内容可能刚被 view.Show 改过尺寸，先把布局刷出来，否则量到的是旧尺寸
            LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
            if (!TryGetScreenBounds(rect, cam, out Vector2 min, out Vector2 max)) return;

            float dx = 0f;
            float dy = 0f;
            if (min.x < m_ScreenMargin) dx = m_ScreenMargin - min.x;
            else if (max.x > Screen.width - m_ScreenMargin) dx = Screen.width - m_ScreenMargin - max.x;
            if (min.y < m_ScreenMargin) dy = m_ScreenMargin - min.y;
            else if (max.y > Screen.height - m_ScreenMargin) dy = Screen.height - m_ScreenMargin - max.y;

            if (Mathf.Approximately(dx, 0f) && Mathf.Approximately(dy, 0f)) return;

            // 越界量是屏幕像素，换算回画布坐标：把轴心的屏幕点平移后重新投影到父矩形上
            Vector2 pivotScreen = RectTransformUtility.WorldToScreenPoint(cam, rect.position);
            Vector2 target = pivotScreen + new Vector2(dx, dy);
            if (rect.parent is RectTransform parent
                && RectTransformUtility.ScreenPointToWorldPointInRectangle(parent, target, cam, out Vector3 clamped))
            {
                rect.position = clamped;
            }
        }
        /// <summary>
        /// 求提示面板当前在屏幕上的包围范围（只统计激活的子节点，隐藏的行不撑大包围盒）。
        /// </summary>
        private static bool TryGetScreenBounds(RectTransform panel, Camera cam, out Vector2 min, out Vector2 max)
        {
            min = new Vector2(float.MaxValue, float.MaxValue);
            max = new Vector2(float.MinValue, float.MinValue);
            bool any = false;
            Vector3[] corners = new Vector3[4];
            foreach (RectTransform rect in panel.GetComponentsInChildren<RectTransform>())
            {
                rect.GetWorldCorners(corners);
                Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
                Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
                min = Vector2.Min(min, Vector2.Min(a, b));
                max = Vector2.Max(max, Vector2.Max(a, b));
                any = true;
            }
            return any;
        }
        public void Hide(ITooltipProviderBase owner = null)
        {
            // 传入 owner 时只隐藏属于自己的提示/创建请求，避免 Exit 误关别人的提示
            if (owner != null)
            {
                bool ownsView = m_View != null && ReferenceEquals(m_Provider, owner);
                bool ownsPending = m_PendingProvider != null && ReferenceEquals(m_PendingProvider, owner);
                if (!ownsView && !ownsPending)
                {
                    return;
                }
            }
            CancelPendingShow();
            if (m_View != null)
            {
                var view = m_View;
                m_View = null;
                m_Provider = null;
                view.Hide();
            }
            else
            {
                m_Provider = null;
            }
        }
        private void CancelPendingShow()
        {
            var cts = m_ShowCts;
            m_ShowCts = null;
            m_PendingProvider = null;
            if (cts != null)
            {
                // 不在这里 Dispose：仍在 await 的 ShowViewAsync 会在 finally 中释放
                cts.Cancel();
            }
        }
        private void OnDestroy()
        {
            CancelPendingShow();
            if (ReferenceEquals(m_Instance, this))
            {
                m_Instance = null;
            }
            if (m_View != null)
            {
                var view = m_View;
                m_View = null;
                m_Provider = null;
                view.Hide();
            }
        }
    }
}
