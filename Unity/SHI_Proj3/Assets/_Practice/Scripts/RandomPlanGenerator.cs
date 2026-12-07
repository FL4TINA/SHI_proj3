using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// P7 테스트용 무작위 적재 계획 (순수 C#). 같은 seed면 언제나(WebGL에서도) 같은 계획이 나온다.
///
/// 만드는 법: 무작위 크기 상자를 무작위 x·z에 "위에서 떨어뜨리듯" 둔다.
///   y = 그 자리(위에서 본 사각형) 아래에 이미 있는 상자들 윗면 중 가장 높은 곳
///   → 상자끼리 겹치지는 않지만, 걸치거나 작은 상자 위에 큰 상자가 얹히는 배치가 자연스럽게 섞인다
/// 결과는 배치 엔진 JSON과 같은 LoadingPlanDto라서 Metrics·StackChecker를 그대로 쓴다.
/// </summary>
public static class RandomPlanGenerator
{
    const float SnapCm = 5f;   // 좌표·치수를 5 cm 단위로 (계획 JSON처럼 보이게, 판정 경계 흔들림 줄이기)

    /// <param name="stackBias">0~1. 기존 상자 위에 맞춰 쌓을 확률 (높을수록 안정적인 더미)</param>
    public static LoadingPlanDto Create(int seed, Vector3 innerCm, int minCount = 10, int maxCount = 14, float stackBias = 0.85f)
    {
        var rng = new System.Random(seed);
        int target = rng.Next(minCount, maxCount + 1);
        var placements = new List<PlacementDto>();
        var boxes = new List<(Vector3 min, Vector3 max)>();

        // 높이 한도에 막혀 못 놓는 경우가 있으니 시도 횟수를 넉넉히
        for (int attempt = 0; attempt < target * 6 && placements.Count < target; attempt++)
        {
            // 치수: [긴 L ≥ 중간 M ≥ 짧은 S] (CLAUDE.md dims_cm 규칙)
            float L = Snap(Range(rng, 20f, 60f));
            float M = Snap(Range(rng, 15f, L));
            float S = Snap(Range(rng, 10f, Mathf.Min(M, 35f)));
            int rot = rng.Next(2) == 0 ? 0 : 90;
            Vector3 size = BoxGeometry.SizeCm(new[] { L, M, S }, rot);
            if (size.x > innerCm.x || size.z > innerCm.z) continue;

            // 위치: stackBias 확률로 "이미 놓인 상자 하나 위에 대충 맞춰" (최대 20 % 걸침), 나머지는 완전 무작위.
            // 완전 무작위만 쓰면 거의 다 무너지는 더미가 되어, 안정·불안정이 섞인 계획이 안 나온다.
            // 맞춰 쌓기는 조건(크기, 실제로 그 상자 윗면에 놓이는지)에 자주 걸리므로 목표 상자를 여러 번 바꿔 본다.
            // (실패하면 바로 다음 시도로 넘기면 잘 안 걸리는 "완전 무작위"만 살아남아 비율이 무너진다)
            bool stack = boxes.Count > 0 && rng.NextDouble() < stackBias;
            if (!TryPlace(rng, boxes, size, innerCm, stack, out Vector3 min)) continue;

            boxes.Add((min, min + size));
            placements.Add(new PlacementDto
            {
                order = placements.Count + 1,
                parcel = $"R-{placements.Count + 1:00}",
                dims_cm = new[] { L, M, S },
                pos_cm = new[] { min.x, min.y, min.z },
                rot_deg = rot,
                weight_kg = Mathf.Round(Range(rng, 0.5f, 10f) * 10f) / 10f,
                fragile = rng.NextDouble() < 0.15,
            });
        }

        return new LoadingPlanDto
        {
            container = $"RND-{seed}",
            camp = "camp-test",
            robot = "arm-1",
            container_inner_cm = new[] { innerCm.x, innerCm.y, innerCm.z },
            placements = placements.ToArray(),
        };
    }

    /// <summary>상자 하나 놓을 자리 찾기. stack이면 기존 상자 위(최대 20 % 걸침), 아니면 완전 무작위 x·z. y는 위에서 떨어뜨린 높이</summary>
    static bool TryPlace(System.Random rng, List<(Vector3 min, Vector3 max)> boxes, Vector3 size, Vector3 innerCm,
        bool stack, out Vector3 min)
    {
        for (int tryNo = 0; tryNo < (stack ? 10 : 1); tryNo++)
        {
            float x, z;
            int onto = -1;
            if (stack)
            {
                onto = rng.Next(boxes.Count);
                var (bMin, bMax) = boxes[onto];
                // 아래 상자보다 너무 크면(1.1배 초과) 다른 상자로. 큰 상자를 작은 상자 위에 얹는 건 완전 무작위 쪽에서만
                if (size.x > (bMax.x - bMin.x) * 1.1f || size.z > (bMax.z - bMin.z) * 1.1f) continue;
                x = Range(rng, bMin.x - 0.2f * size.x, Mathf.Max(bMin.x - 0.2f * size.x, bMax.x - 0.8f * size.x));
                z = Range(rng, bMin.z - 0.2f * size.z, Mathf.Max(bMin.z - 0.2f * size.z, bMax.z - 0.8f * size.z));
            }
            else
            {
                x = Range(rng, 0f, innerCm.x - size.x);
                z = Range(rng, 0f, innerCm.z - size.z);
            }
            x = Mathf.Clamp(Snap(x), 0f, innerCm.x - size.x);
            z = Mathf.Clamp(Snap(z), 0f, innerCm.z - size.z);

            // 위에서 떨어뜨리기: 발자국이 겹치는 상자들 중 가장 높은 윗면
            float y = 0f;
            foreach (var (bMin, bMax) in boxes)
                if (x < bMax.x && bMin.x < x + size.x && z < bMax.z && bMin.z < z + size.z)
                    y = Mathf.Max(y, bMax.y);
            if (y + size.y > innerCm.y) continue;
            // 맞춰 쌓기인데 옆의 더 높은 상자 모서리에 걸려 버렸으면 다른 자리로 (목표 상자 윗면에 실제로 놓여야 함)
            if (onto >= 0 && Mathf.Abs(y - boxes[onto].max.y) > 0.01f) continue;

            min = new Vector3(x, y, z);
            return true;
        }
        min = default;
        return false;
    }

    static float Range(System.Random rng, float min, float max) => min + (float)rng.NextDouble() * Mathf.Max(0f, max - min);

    static float Snap(float v) => Mathf.Round(v / SnapCm) * SnapCm;
}
