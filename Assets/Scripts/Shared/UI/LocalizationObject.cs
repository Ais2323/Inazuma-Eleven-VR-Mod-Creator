using UnityEngine;
using UnityEngine.UI;

public class LocalizationObject : BaseUIController
{
    public string targetLoc;
    [Tooltip("Optional translation key for the button's three-second hover description.")]
    public string descriptionLoc;
    private Text target;
    [SerializeField] private string textSection;
    private Dropdown dropdown;
    private System.Func<int,string> optionText;
    private LocalizedButtonTooltip tooltip;

    public override void UpdateLocalization()
    {
        if (target && !string.IsNullOrEmpty(targetLoc))
            target.text = LocalizationManager.GetText(targetLoc,
                string.IsNullOrEmpty(textSection) ? gameObject.scene.name : textSection);
        if (dropdown && optionText != null)
        {
            for (int i = 0; i < dropdown.options.Count; i++)
                dropdown.options[i].text = optionText(i);
            dropdown.RefreshShownValue();
        }
        if (tooltip && isActiveAndEnabled) tooltip.Refresh(this);
    }

    void Awake()
    {
        target = GetComponent<Text>();
    }

    // Fixed option lists keep the selected index and never invoke edit callbacks on translation.
    public static void BindOptions(Dropdown menu, int count, System.Func<int,string> translate)
    {
        menu.ClearOptions();
        for (int i = 0; i < count; i++) menu.options.Add(new Dropdown.OptionData());
        var loc = menu.gameObject.AddComponent<LocalizationObject>();
        loc.dropdown = menu;
        loc.optionText = translate;
        loc.RegisterLocalization();
    }

    public static void BindOptions(Dropdown menu, string section, params string[] keys)
        => BindOptions(menu, keys.Length, i => LocalizationManager.GetText(keys[i], section));

    // Shared runtime controls can use the same translation section in multiple scenes.
    public static void BindText(Text label, string key, string section)
    {
        var loc = label.GetComponent<LocalizationObject>() ?? label.gameObject.AddComponent<LocalizationObject>();
        loc.target = label;
        loc.targetLoc = key;
        loc.textSection = section;
        loc.descriptionLoc = null;
        loc.enabled = true;
        loc.RegisterLocalization();
    }

    // Script-built buttons may have a cloned label whose localization is disabled.
    public static void Describe(Button button, string key)
    {
        if (!button) return;
        var loc = button.GetComponent<LocalizationObject>();
        if (!loc || !loc.enabled) loc = button.gameObject.AddComponent<LocalizationObject>();
        loc.descriptionLoc = key;
        if (loc.isActiveAndEnabled) loc.BindTooltip();
    }

    void OnEnable() => BindTooltip();

    void BindTooltip()
    {
        if (string.IsNullOrWhiteSpace(descriptionLoc)) return;
        Selectable button = GetComponentInParent<Button>();
        if (!button) button = GetComponentInParent<Toggle>();
        if (!button) return;
        tooltip = button.GetComponent<LocalizedButtonTooltip>() ??
            button.gameObject.AddComponent<LocalizedButtonTooltip>();
        tooltip.Bind(this);
    }

    void OnDisable()
    {
        if (tooltip) tooltip.Unbind(this);
    }
}
