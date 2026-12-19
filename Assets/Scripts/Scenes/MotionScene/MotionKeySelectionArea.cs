using UnityEngine;using UnityEngine.EventSystems;using UnityEngine.InputSystem;

public sealed class MotionKeySelectionArea:MonoBehaviour,IPointerDownHandler,IPointerUpHandler,IBeginDragHandler,IDragHandler,IEndDragHandler {
 public MotionSceneController controller;public RectTransform selectionBox;Vector2 start;bool additive,dragged;
 internal static bool Additive=>Keyboard.current!=null&&(Keyboard.current.leftCtrlKey.isPressed||Keyboard.current.rightCtrlKey.isPressed||Keyboard.current.leftShiftKey.isPressed||Keyboard.current.rightShiftKey.isPressed);
 internal static bool Toggle=>Keyboard.current!=null&&(Keyboard.current.leftCtrlKey.isPressed||Keyboard.current.rightCtrlKey.isPressed);
 internal static bool Range=>Keyboard.current!=null&&(Keyboard.current.leftShiftKey.isPressed||Keyboard.current.rightShiftKey.isPressed);
 Vector2 Point(PointerEventData e){RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform,e.position,e.pressEventCamera,out var point);return point;}
 int Frame(float x){var r=((RectTransform)transform).rect;return Mathf.RoundToInt(Mathf.Clamp01((x-r.xMin)/r.width)*controller.Document.lengthFrames);}
 public void OnPointerDown(PointerEventData e){if(e.button!=PointerEventData.InputButton.Left||controller.Document==null)return;start=Point(e);additive=Additive;dragged=false;controller.BeginKeyBox();}
 public void OnBeginDrag(PointerEventData e){if(e.button!=PointerEventData.InputButton.Left)return;dragged=true;if(selectionBox!=null)selectionBox.gameObject.SetActive(true);}
 public void OnDrag(PointerEventData e){if(!dragged||controller.Document==null)return;var end=Point(e);controller.SelectKeyRange(Frame(start.x),Frame(end.x),additive);if(selectionBox==null)return;var rect=((RectTransform)transform).rect;selectionBox.anchorMin=selectionBox.anchorMax=new Vector2(.5f,.5f);selectionBox.pivot=Vector2.zero;selectionBox.anchoredPosition=new Vector2(Mathf.Min(start.x,end.x),rect.yMin);selectionBox.sizeDelta=new Vector2(Mathf.Abs(end.x-start.x),rect.height);}
 public void OnEndDrag(PointerEventData e){dragged=false;if(selectionBox!=null)selectionBox.gameObject.SetActive(false);}
 public void OnPointerUp(PointerEventData e){if(e.button!=PointerEventData.InputButton.Left)return;if(!dragged&&!additive&&controller.Document!=null)controller.ClearSelectedKeys();}
 void OnDisable(){dragged=false;if(selectionBox!=null)selectionBox.gameObject.SetActive(false);}
}
