using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// 화물 리프트(수직 컨베이어) 하나: 1층 벨트 높이 ↔ 2층(냉동 구역) 벨트 높이. 한 번에 물건 하나.
/// 그레이박스(CenterGraybox.CargoLift)가 만든 "{name}_Platform" 판을 찾아 물건과 같이 오르내린다. 판이 없어도 물건은 옮긴다.
/// MonoBehaviour가 아니라서 부르는 쪽이 StartCoroutine(lift.Carry(...))로 돌린다. Busy는 Carry를 부르는 즉시 참.
/// </summary>
public class CargoLift
{
    // TODO(팀 확정) 리프트 속도 (실제 VRC 약 0.5 ~ 1 m/s)
    const float RideSeconds = 4f, SlideSeconds = 0.5f;

    readonly Transform platform;
    readonly Vector3 at;
    readonly float lowY, highY;   // 판 윗면 = 벨트 높이
    bool atTop;

    public bool Busy { get; private set; }

    public CargoLift(string name, Vector3 at, bool startAtTop)
    {
        var p = GameObject.Find(name + "_Platform");
        platform = p != null ? p.transform : null;
        this.at = new Vector3(at.x, 0f, at.z);
        lowY = CenterLayout.BeltTopY;
        highY = CenterLayout.FloorY + CenterLayout.BeltTopY;
        atTop = startAtTop;
    }

    /// <summary>
    /// item을 리프트 판에 올려 up이면 2층, 아니면 1층으로 옮긴 뒤, canUnload()가 참이 될 때까지 기다렸다가 unload(item)으로 넘긴다.
    /// 판이 반대쪽에 있으면 먼저 빈 채로 데려온다
    /// </summary>
    public IEnumerator Carry(Transform item, bool up, Func<bool> canUnload, Action<Transform> unload)
    {
        Busy = true;
        if (atTop == up) yield return MovePlatform(!up, null);   // 빈 판을 태우는 층으로

        // 벨트 끝 → 판 가운데로 밀어 넣기
        float startY = up ? lowY : highY;
        if (item != null)
        {
            Vector3 from = item.position, to = new(at.x, startY + item.localScale.y / 2f, at.z);
            for (float t = 0f; t < SlideSeconds; t += Time.deltaTime)
            {
                if (item == null) break;
                item.position = Vector3.Lerp(from, to, t / SlideSeconds);
                yield return null;
            }
        }
        yield return MovePlatform(up, item);

        while (!canUnload()) yield return null;
        if (item != null) unload(item);
        Busy = false;
    }

    IEnumerator MovePlatform(bool toTop, Transform item)
    {
        float y0 = atTop ? highY : lowY, y1 = toTop ? highY : lowY;
        for (float t = 0f; t < RideSeconds; t += Time.deltaTime)
        {
            float y = Mathf.Lerp(y0, y1, Mathf.SmoothStep(0f, 1f, t / RideSeconds));
            Place(y, item);
            yield return null;
        }
        Place(y1, item);
        atTop = toTop;
    }

    void Place(float beltY, Transform item)
    {
        if (platform != null) platform.position = new Vector3(at.x, beltY - 0.05f, at.z);
        if (item != null) item.position = new Vector3(at.x, beltY + item.localScale.y / 2f, at.z);
    }
}
