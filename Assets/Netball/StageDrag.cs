using UnityEngine;
using UnityEngine.EventSystems;

// Dragging the stage image slides the cards. A tap that isn't the end of a drag calls onTap (the team screen's plus card).
// Kept in its own file: Unity only links a component in a scene to its script when the file name matches the class.
public class StageDrag : MonoBehaviour, IDragHandler, IPointerClickHandler {
    public AthleteStage stage;
    public System.Action onTap;

    public void OnDrag(PointerEventData eventData) {
        if (stage != null) stage.Slide(eventData.delta.x);
    }

    public void OnPointerClick(PointerEventData eventData) {
        if (!eventData.dragging && onTap != null) onTap();
    }
}
