using UnityEngine;
using UnityEngine.UI;

public sealed partial class HissatsuSceneController
{
    [SerializeField] Button clearButton, cancelClear, confirmClear;
    [SerializeField] GameObject clearDialog;

    void InitializeClear()
    {
        clearButton.onClick.AddListener(AskClear);
        cancelClear.onClick.AddListener(() => CloseClearDialog(false));
        confirmClear.onClick.AddListener(() => CloseClearDialog(true));
        clearDialog.SetActive(false);
    }

    void AskClear()
    {
        if(settings==null||selectionLoading||Loading.IsRunning||clearDialog.activeSelf)return;
        clearDialog.transform.SetAsLastSibling();
        clearDialog.SetActive(true);
        cancelClear.Select();
    }

    void CloseClearDialog(bool confirm)
    {
        clearDialog.SetActive(false);
        if(!confirm){
            clearButton.Select();
            return;
        }

        ++ticket;
        pendingAuthoredSelection=null;
        playing=dragging=resumeAfterDrag=false;
        position=0;
        StopAudio();
        nativeAudio.Clear();
        audioEvent=null;
        ShowPlaybackPreview(null);
        ClearImportedPreviews();
        active=null;
        lastLoggedCut=null;
        if(stadium?.Root!=null)stadium.Root.SetActive(true);
        ClearTelop();
        settings=null;
        selected=null;
        alternateAnimation=false;
        selectedClip=-1;
        editorMode=0;
        addingClip=false;
        pickerSkill=null;
        clipAnimationDropdown?.SetValueWithoutNotify(0);
        RefreshPickerMotions();
        BuildClipRows();
        RefreshModes();
        RefreshInfo();
        UpdateButtons();
        UpdateControls();
        UpdateTarget();
        if(addButton!=null&&addButton.interactable)addButton.Select();
    }
}
