using UnityEngine;using UnityEngine.EventSystems;
public sealed class MotionKeyHandle : MonoBehaviour,IPointerDownHandler,IBeginDragHandler,IDragHandler,IEndDragHandler {
 MotionSceneController controller;MotionKey key;
 internal MotionKey Key=>key;
 internal void Bind(MotionSceneController owner,MotionKey value){controller=owner;key=value;}
 public void OnPointerDown(PointerEventData e){if(e.button==PointerEventData.InputButton.Left)controller.SelectTimelineKey(key,MotionKeySelectionArea.Additive,MotionKeySelectionArea.Toggle,MotionKeySelectionArea.Range);}
 public void OnBeginDrag(PointerEventData e){if(e.button==PointerEventData.InputButton.Left)controller.BeginEdit();}
 public void OnDrag(PointerEventData e){if(e.button!=PointerEventData.InputButton.Left)return;var rect=(RectTransform)transform.parent;RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,e.position,e.pressEventCamera,out var local);float t=Mathf.Clamp01((local.x-rect.rect.xMin)/rect.rect.width);controller.MoveSelectedKeys(key,Mathf.RoundToInt(t*controller.Document.lengthFrames));}
 public void OnEndDrag(PointerEventData e){if(e.button==PointerEventData.InputButton.Left)controller.EndEdit();}
}
