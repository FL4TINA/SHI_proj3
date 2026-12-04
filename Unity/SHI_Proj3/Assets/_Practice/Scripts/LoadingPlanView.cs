using System.Linq;
using UnityEngine;

/// <summary>
/// P4 테스트용: 적재 계획을 불러와 상자 큐브를 만든다. (P5에서 애니메이션을 붙여 LoadingPlayer로 발전)
///
/// 씬 구성:
///   Container (빈 오브젝트)  ← 롤테이너 내부 원점 = 왼쪽 앞 바닥 모서리. 상자는 이 자식으로 생성
///   이 스크립트를 아무 오브젝트에 붙이고 Container 칸 연결
/// </summary>
public class LoadingPlanView : MonoBehaviour
{
    [SerializeField] Transform container;                                       // 상자들의 부모
    // 상자에 쓸 URP 머티리얼 (예: M_Kraft). 비우면 Primitive 기본 머티리얼을 쓰는데,
    // WebGL 빌드에서는 그 셰이더가 빠져 분홍색으로 나온다 → 꼭 넣을 것
    [SerializeField] Material boxMaterial;
    [SerializeField] Color kraft = new Color32(0xC9, 0x9A, 0x5F, 0xFF);         // #C99A5F 일반 상자
    [SerializeField] Color fragileColor = new Color32(0xD9, 0x23, 0x1A, 0xFF);  // #D9231A 파손주의

    // 불러온 계획 (Gizmo 표시용으로 보관)
    // NonSerialized: 에디터 도메인 리로드 때 Unity가 private 필드도 복원해서 빈 DTO(배열 길이 0)가 생기는 것을 막는다
    [System.NonSerialized] LoadingPlanDto plan;

    // async void 는 Unity 이벤트 함수에서만 쓴다. 안에서 난 예외는 밖에서 못 받으므로 직접 try/catch
    async void Start()
    {
        // 타입은 인터페이스로, 실제 객체만 Mock → API로 바꿀 때 이 한 줄만 바뀐다
        IDataSource dataSource = new MockDataSource();

        try
        {
            plan = await dataSource.GetLoadingPlan("RC-01");
            if (this == null) return;   // 기다리는 동안 오브젝트가 파괴됐으면(씬 전환 등) 중단

            Debug.Log($"[P4] {plan.container}: placements {plan.placements.Length}개");

            // JSON이 이미 순서대로여도, 실행 순서는 order 기준으로 보장
            foreach (var p in plan.placements.OrderBy(x => x.order))
                SpawnBox(p);
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
        }
    }

    void SpawnBox(PlacementDto p)
    {
        // 1) cm 계산 (순수 함수)
        Vector3 sizeCm = BoxGeometry.SizeCm(p.dims_cm, p.rot_deg);
        Vector3 centerCm = BoxGeometry.CenterCm(Units.ToVector3(p.pos_cm), sizeCm);

        // 2) 큐브 생성 (기본 Cube = 1×1×1 m → scale에 m 크기를 그대로 넣으면 된다)
        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = p.parcel;

        // 3) 롤테이너 자식으로. false = 월드 위치 유지 안 함 → 아래 local 값이 그대로 적용
        box.transform.SetParent(container, false);
        box.transform.localPosition = Units.CmToM(centerCm);
        box.transform.localScale = Units.CmToM(sizeCm);
        box.transform.localRotation = Quaternion.identity;   // rot_deg는 이미 크기 축 교환으로 반영됨

        // 4) 색 (URP Lit도 material.color가 Base Color에 연결됨)
        var r = box.GetComponent<Renderer>();
        if (boxMaterial != null) r.sharedMaterial = boxMaterial;   // 빌드에 셰이더가 포함되는 에셋 머티리얼
        r.material.color = p.fragile ? fragileColor : kraft;       // .material = 상자별 복사본 → 색을 따로 바꿔도 에셋은 그대로
    }

    // Scene 뷰에 롤테이너 내부 크기를 노란 선으로 표시 → 상자가 삐져나오는지 눈으로 확인
    void OnDrawGizmos()
    {
        if (container == null) return;
        Vector3 innerCm = plan?.container_inner_cm != null
            ? Units.ToVector3(plan.container_inner_cm)
            : new Vector3(100f, 160f, 80f);   // 불러오기 전 기본값 (mock과 같음)

        Gizmos.matrix = container.localToWorldMatrix;
        Gizmos.color = new Color(1f, 0.77f, 0f);   // 안전 노랑
        Vector3 innerM = Units.CmToM(innerCm);
        Gizmos.DrawWireCube(innerM * 0.5f, innerM);   // 원점이 모서리이므로 중심은 크기의 절반
    }
}
