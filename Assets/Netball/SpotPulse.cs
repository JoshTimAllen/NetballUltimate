using UnityEngine;

// A gentle breathe on a ground marker, so a picked spot catches the eye without a hard outline
public class SpotPulse : MonoBehaviour {
    Vector3 baseScale;

    void Awake() {
        baseScale = transform.localScale;
    }

    void Update() {
        float k = 1f + 0.06f * Mathf.Sin(Time.unscaledTime * 5f);
        transform.localScale = new Vector3(baseScale.x * k, baseScale.y * k, baseScale.z);
    }
}
