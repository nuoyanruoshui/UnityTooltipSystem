# TooltipSystem

通用 UI 提示框系统，命名空间 `NuoYan.TooltipSystem`，核心脚本为 [TooltipSystem.cs](./TooltipSystem.cs)。

## 特性

- 支持同步创建和异步创建（UniTask）两种提示视图。
- 单例 `TooltipSystem.Instance` 自动查找或创建，创建后 `DontDestroyOnLoad`。
- 首次显示时自动创建 `ScreenSpaceOverlay` 画布（`sortingOrder = 10000`）和 `TooltipContainer` 容器。
- 视图挂到容器下后，自动补一个 `CanvasGroup` 并设置 `alpha = 1`、`interactable = false`、`blocksRaycasts = false`。
- 显示在鼠标位置，并按所有激活子节点的实际渲染范围限制在屏幕内；边缘留白由 `m_ScreenMargin` 控制，默认 8 像素。
- `ITooltipView.AlwaysFollowPoint` 为 `true` 时每帧跟随鼠标；为 `false` 时只在显示那一刻定位。
- `Hide(owner)` 只关闭属于该来源的提示，避免别的提示退出时误关当前提示。
- 连续 `Show` / `Hide` 会取消尚未完成的异步创建，已被取消或顶替的视图会调用 `Hide` 归还。
- 视图自行 `SetActive(false)`（例如没有可展示的数据）时，系统在 `Update` 中调用 `Hide` 收尾。

## 接口

| 接口 | 说明 |
|---|---|
| `ITooltipProviderBase` | 提示来源的公共标识，也是 `Hide(owner)` 判断归属的依据，不承载创建逻辑。 |
| `ITooltipProvider` | 同步创建视图：`ITooltipView CreateView()`。 |
| `IAsyncTooltipProvider` | 异步创建视图：`UniTask<ITooltipView> CreateViewAsync(CancellationToken)`。实现时应把 `CancellationToken` 传给资源加载/对象池加载。 |
| `ITooltipView` | 提示视图：`AlwaysFollowPoint`、`Show(ITooltipProviderBase provider)`、`Hide()`。`Show` 收到的 `provider` 就是发起 `Show` 的来源，可据此读取要显示的数据。 |

## 公共 API

```csharp
// 统一入口，按 provider 实现的接口分发到同步/异步 Show
TooltipSystem.Instance.Show(provider);

// 也可以直接调用对应重载
TooltipSystem.Instance.Show(syncProvider);
TooltipSystem.Instance.Show(asyncProvider);

// 关闭当前提示（不传 owner 时强制关闭，并取消 pending 请求）
TooltipSystem.Instance.Hide();

// 只关闭属于 owner 的当前提示 / pending 请求
TooltipSystem.Instance.Hide(owner);
```

## 使用示例

来源实现 `IAsyncTooltipProvider`，视图实现 `ITooltipView`：

```csharp
public class MyItemSlot : MonoBehaviour, IAsyncTooltipProvider
{
    public async UniTask<ITooltipView> CreateViewAsync(CancellationToken cancellationToken = default)
    {
        return await MyTooltipView.Create(cancellationToken);
    }

    public void OnPointerEnter() => TooltipSystem.Instance.Show(this);
    public void OnPointerExit() => TooltipSystem.Instance.Hide(this);
}

public class MyTooltipView : MonoBehaviour, ITooltipView
{
    public bool AlwaysFollowPoint => false;

    public void Show(ITooltipProviderBase provider)
    {
        // provider 即调用 Show 的来源，按需读取数据并填充视图
        gameObject.SetActive(true);
    }

    public void Hide()
    {
        // 视图来自对象池时，必须在这里归还；系统不负责视图的生命周期
        GameObjectPoolHelper.Release(gameObject);
    }
}
```

当前项目中的实际用法：

- [MaterialSlot.cs](../UI/SiYi/Material/MaterialSlot.cs) 和 [ItemEntityController.cs](../../Z-CardGameFight/4_View/PlayerActionPanelController/ItemEntityController.cs) 是提示来源。
- [MaterialItemInfo.cs](../UI/SiYi/Material/MaterialItemInfo.cs) 是物品详情视图，内部用对象池获取和归还实例，并处理淡入淡出。
- 物品详情预制体位于 `Assets/GameMain/UI/Tooltips/MaterialItemInfo.prefab`，需要在对象池配置 `Assets/Resources/GameObjectPool/PoolConfig.asset` 中注册后才能被异步加载。

## 注意事项

- 视图实例的创建和销毁/回收由来源和视图自身管理，`TooltipSystem` 只负责创建请求、挂载、显示、定位和关闭。
- `CreateView` 返回的视图如果继承 `UnityEngine.Component`，系统会把它挂到 `TooltipContainer` 下并在 `Show` 前后定位；非组件视图不会挂载和定位。
- 系统强制修改视图根节点的 `CanvasGroup` 状态；视图若需要淡入淡出，请在 `Show` / `Hide` 中自行驱动 `CanvasGroup.alpha`。
- 来源的物品数据可能在异步创建期间变化；来源应在数据变化时调用 `TooltipSystem.Instance.Hide(this)`，避免展示过期内容（`MaterialSlot` 的内容变更路径均已这样处理）。
- 系统不处理视图创建失败以外的异常：`Show` / `Hide` 中的异常会被捕获并输出到 Console。

## 元数据

同目录的 [project.json](./project.json) 按 Unity UPM 包清单字段记录模块信息（名称、版本、Unity 版本与依赖）。
