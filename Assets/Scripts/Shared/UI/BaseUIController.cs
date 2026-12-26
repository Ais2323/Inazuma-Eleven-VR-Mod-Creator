using UnityEngine;

public abstract class BaseUIController : MonoBehaviour
{
    bool registered;

    protected virtual void Start() => RegisterLocalization();

    // Dynamic controls can be created inside a panel that has never been shown.
    protected void RegisterLocalization()
    {
        if (!registered)
        {
            LocalizationManager.AddComponment(this);
            registered = true;
        }
        UpdateLocalization();
    }
    public abstract void UpdateLocalization();
}
