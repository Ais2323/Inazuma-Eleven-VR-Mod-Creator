using UnityEngine;
using UnityEngine.UI;

public sealed partial class HissatsuSceneController
{
    Button clearButton, cancelClear;
    GameObject clearDialog;

    void InitializeClear()
    {
        if(!loadButton)return;
        var canvas=loadButton.GetComponentInParent<Canvas>();
        if(!canvas)return;

        Button MakeButton(Transform parent,string key,UnityEngine.Events.UnityAction action)
        {
            var button=Instantiate(loadButton,parent,false);
            button.name=key;
            button.interactable=true;
            button.onClick=new Button.ButtonClickedEvent();
            button.onClick.AddListener(action);
            LocalizationObject.BindText(button.GetComponentInChildren<Text>(true),key,"HissatsuScene");
            return button;
        }

        clearButton=MakeButton(loadButton.transform.parent,"ClearMove",AskClear);
        LocalizationObject.Describe(clearButton,"ClearMoveDescription");

        RectTransform Panel(Transform parent,string name,Color color)
        {
            var image=new GameObject(name,typeof(RectTransform),typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(parent,false);
            image.gameObject.layer=parent.gameObject.layer;
            image.color=color;
            return image.rectTransform;
        }
        var overlay=Panel(canvas.transform,"ClearMoveDialog",new Color(0,0,0,.6f));
        overlay.anchorMin=Vector2.zero;
        overlay.anchorMax=Vector2.one;
        overlay.sizeDelta=Vector2.zero;
        clearDialog=overlay.gameObject;
        clearDialog.SetActive(false);

        var card=Panel(overlay,"Warning",new Color(.15f,.15f,.15f));
        card.sizeDelta=new Vector2(500,200);
        var label=Instantiate(loadButton.GetComponentInChildren<Text>(true),card,false);
        label.rectTransform.anchorMin=label.rectTransform.anchorMax=new Vector2(.5f,.5f);
        label.rectTransform.sizeDelta=new Vector2(456,112);
        label.rectTransform.anchoredPosition=new Vector2(0,28);
        label.color=Color.white;
        label.fontSize=18;
        label.alignment=TextAnchor.MiddleCenter;
        label.horizontalOverflow=HorizontalWrapMode.Wrap;
        LocalizationObject.BindText(label,"ClearMoveWarning","HissatsuScene");

        cancelClear=MakeButton(card,"ClearMoveCancel",()=>CloseClearDialog(false));
        var confirm=MakeButton(card,"ClearMoveConfirm",()=>CloseClearDialog(true));
        void Place(Button button,int side,Button other)
        {
            var rect=(RectTransform)button.transform;
            rect.anchorMin=rect.anchorMax=new Vector2(.5f,.5f);
            rect.sizeDelta=new Vector2(212,40);
            rect.anchoredPosition=new Vector2(side*116,-58);
            button.navigation=new Navigation{mode=Navigation.Mode.Explicit,selectOnLeft=other,selectOnRight=other};
        }
        Place(cancelClear,-1,confirm);
        Place(confirm,1,cancelClear);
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
