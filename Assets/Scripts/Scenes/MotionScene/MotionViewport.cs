using UnityEngine;using UnityEngine.EventSystems;
public sealed class MotionViewport : MonoBehaviour,IPointerDownHandler,IPointerUpHandler,IDragHandler {
 public MotionSceneController controller;
 public void OnPointerDown(PointerEventData e)=>controller.PointerDown(e);
 public void OnPointerUp(PointerEventData e)=>controller.PointerUp(e);
 public void OnDrag(PointerEventData e)=>controller.PointerDrag(e);
}
