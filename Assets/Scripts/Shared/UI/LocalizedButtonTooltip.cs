using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Receive events on the button so moving between its icon and label keeps the timer.
[DisallowMultipleComponent]
public sealed class LocalizedButtonTooltip : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler
{
    const float Delay = 3f;
    static LocalizedButtonTooltip owner;
    static Canvas overlay;
    static RectTransform panel;
    static Text label;
    LocalizationObject source;
    bool delayElapsed;

    public void Bind(LocalizationObject value)
    {
        if (source != value) Cancel();
        source = value;
    }

    public void Unbind(LocalizationObject value)
    {
        if (source != value) return;
        Cancel();
        source = null;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!source || Mouse.current == null || eventData.dragging) return;
        if (owner) owner.Cancel();
        owner = this;
        SceneManager.activeSceneChanged += SceneChanged;
        StartCoroutine(Hover());
    }

    public void OnPointerExit(PointerEventData eventData) => Cancel();
    public void OnPointerDown(PointerEventData eventData) => Cancel();
    void OnDisable() => Cancel();
    void SceneChanged(Scene previous, Scene next) => Cancel();
    void OnApplicationFocus(bool focused) { if (!focused) Cancel(); }

    void Cancel()
    {
        if (owner != this) return;
        SceneManager.activeSceneChanged -= SceneChanged;
        owner = null;
        delayElapsed = false;
        StopAllCoroutines();
        if (overlay) overlay.gameObject.SetActive(false);
    }

    IEnumerator Hover()
    {
        float showAt = Time.unscaledTime + Delay;
        int width = 0, height = 0;
        while (source && source.isActiveAndEnabled && Mouse.current != null)
        {
            if (Time.unscaledTime >= showAt)
            {
                if (width != Screen.width || height != Screen.height)
                {
                    width = Screen.width;
                    height = Screen.height;
                    delayElapsed = true;
                    Show();
                }
                if (overlay && overlay.isActiveAndEnabled) PositionAt(Mouse.current.position.ReadValue());
            }
            yield return null;
        }
        Cancel();
    }

    public void Refresh(LocalizationObject value)
    {
        if (source == value && owner == this && delayElapsed) Show();
    }

    void Show()
    {
        if (!LocalizationManager.TryGetText(source.descriptionLoc, source.gameObject.scene.name, out var text)
            || string.IsNullOrWhiteSpace(text))
        {
            if (overlay) overlay.gameObject.SetActive(false);
            return;
        }
        if (!overlay) CreateOverlay();
        overlay.gameObject.SetActive(true);
        label.text = text;
        label.resizeTextForBestFit = false;
        float width = Mathf.Min(340f, Screen.width - 32f, Mathf.Ceil(label.preferredWidth));
        panel.sizeDelta = new Vector2(Mathf.Max(1, width) + 24f, 0);
        float height = Mathf.Ceil(label.preferredHeight) + 16f;
        label.resizeTextForBestFit = height > Screen.height - 8f;
        panel.sizeDelta = new Vector2(panel.sizeDelta.x, Mathf.Min(Screen.height - 8f, height));
        if (Mouse.current != null) PositionAt(Mouse.current.position.ReadValue());
    }

    internal static void PositionAt(Vector2 cursor)
    {
        Vector2 size = panel.sizeDelta;
        float x = cursor.x + 16, y = cursor.y - 20 - size.y;
        if (x + size.x > Screen.width - 4) x = cursor.x - size.x - 16;
        if (y < 4) y = cursor.y + 16;
        panel.anchoredPosition = new Vector2(Mathf.Clamp(x, 4, Screen.width - size.x - 4),
            Mathf.Clamp(y, 4, Screen.height - size.y - 4));
    }

    static void CreateOverlay()
    {
        // One pixel-space overlay without a GraphicRaycaster, shared by cached scenes.
        overlay = new GameObject("Button Tooltip", typeof(Canvas)).GetComponent<Canvas>();
        DontDestroyOnLoad(overlay.gameObject);
        overlay.renderMode = RenderMode.ScreenSpaceOverlay;
        overlay.sortingOrder = short.MaxValue;
        var background = new GameObject("Background", typeof(Image)).GetComponent<Image>();
        background.color = new Color(0.06f, 0.07f, 0.1f, 0.95f);
        background.raycastTarget = false;
        panel = background.rectTransform;
        panel.SetParent(overlay.transform, false);
        panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.zero;
        label = new GameObject("Description", typeof(Text)).GetComponent<Text>();
        label.raycastTarget = false;
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 16;
        label.supportRichText = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.resizeTextMinSize = 10;
        label.resizeTextMaxSize = 16;
        var rect = label.rectTransform;
        rect.SetParent(panel, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(12, 8);
        rect.offsetMax = -rect.offsetMin;
    }
}
