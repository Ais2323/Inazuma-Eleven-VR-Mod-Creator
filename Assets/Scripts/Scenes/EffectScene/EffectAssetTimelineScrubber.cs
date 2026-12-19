using UnityEngine;using UnityEngine.EventSystems;

public sealed class EffectAssetTimelineScrubber:MonoBehaviour,IPointerDownHandler,IBeginDragHandler {
 public EffectSceneController controller;
 public void OnPointerDown(PointerEventData data){if(data.button==PointerEventData.InputButton.Left&&controller!=null)controller.PauseAssetPlayback();}
 public void OnBeginDrag(PointerEventData data)=>OnPointerDown(data);
}
