using System.Collections;
using UnityEngine;

/// <summary>
/// 무인 드론 스테이션: 위 미닫이 문 2짝(Dock_Door_L은 −x, R은 +x로 빠짐)과 착륙 패드 리프트.
///  - Deploy: 문 열기 → 패드 올리기 (윗면 0.80 m, 드론 이착륙 자리)
///  - Stow:   패드 내리기 (0.35 m, 드론을 품음) → 문 닫기 (충전·보관)
/// 드론은 착륙해 있는 동안 패드의 자식이 되어 함께 오르내린다 (DroneInspectorController)
/// </summary>
public class DroneDock : MonoBehaviour
{
    [SerializeField] Transform doorL, doorR, pad;
    [SerializeField] float doorSeconds = 1.4f, padSeconds = 1.6f;
    [SerializeField] bool startDeployed = true;

    public Transform Pad => pad;
    public Vector3 PadTop => pad.position;
    public bool IsDeployed { get; private set; }
    public bool Busy { get; private set; }
    public string Status => Busy ? (IsDeployed ? "닫는 중" : "여는 중") : IsDeployed ? "열림 (이착륙 가능)" : "닫힘 (보관·충전)";

    Vector3 doorLClosed, doorRClosed, padUp;

    void Awake()
    {
        if (doorL == null) doorL = transform.Find("Dock_Door_L");
        if (doorR == null) doorR = transform.Find("Dock_Door_R");
        if (pad == null) pad = transform.Find("Dock_Pad");
        doorLClosed = doorL.localPosition;   // FBX는 문 닫힘 · 패드 올림 상태로 내보냄
        doorRClosed = doorR.localPosition;
        padUp = pad.localPosition;
        Set(startDeployed ? 1f : 0f, startDeployed ? 1f : 0f);
        IsDeployed = startDeployed;
    }

    static float Travel => Units.CmToM(DroneSpec.DoorTravelCm);
    static float Drop => Units.CmToM(DroneSpec.PadRaisedCm - DroneSpec.PadStowedCm);

    /// <summary>door 0 = 닫힘, 1 = 열림 / lift 0 = 내림, 1 = 올림</summary>
    void Set(float door, float lift)
    {
        doorL.localPosition = doorLClosed + Vector3.left * Travel * door;
        doorR.localPosition = doorRClosed + Vector3.right * Travel * door;
        pad.localPosition = padUp + Vector3.down * Drop * (1f - lift);
    }

    public void Deploy() { if (!Busy && !IsDeployed) StartCoroutine(Run(true)); }
    public void Stow() { if (!Busy && IsDeployed) StartCoroutine(Run(false)); }

    IEnumerator Run(bool open)
    {
        Busy = true;
        if (open)
        {
            yield return Animate(t => Set(t, 0f), doorSeconds);
            yield return Animate(t => Set(1f, t), padSeconds);
        }
        else
        {
            yield return Animate(t => Set(1f, 1f - t), padSeconds);
            yield return Animate(t => Set(1f - t, 0f), doorSeconds);
        }
        IsDeployed = open;
        Busy = false;
    }

    static IEnumerator Animate(System.Action<float> apply, float seconds)
    {
        for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
        {
            apply(Mathf.SmoothStep(0f, 1f, t));
            yield return null;
        }
        apply(1f);
    }
}
