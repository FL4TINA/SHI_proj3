using System.Threading.Tasks;

/// <summary>
/// 데이터를 어디서 가져오는지 숨기는 인터페이스 (CLAUDE.md "코드 구조 원칙" 1번, 완성됨).
///  - MockDataSource: StreamingAssets/mock/*.json
///  - ApiDataSource (나중에): FastAPI REST
/// 화면 쪽 코드는 IDataSource만 알고, 어느 구현인지 모른다 → 바꿔 끼우기만 하면 된다.
///
/// Task를 반환하는 이유: 파일이든 API든 "다운로드"라서 시간이 걸리고,
/// WebGL은 스레드가 하나뿐이라 기다리는 동안 멈추면 화면이 굳는다.
/// </summary>
public interface IDataSource
{
    Task<ItemDto[]> GetItems(string station);          // station: "inbound" | "outbound"
    Task<SlottingDto[]> GetSlotting();
    Task<PackingDto[]> GetPacking();
    Task<LoadingPlanDto> GetLoadingPlan(string containerId);
    Task<BoxSizeDto[]> GetBoxSizes();                  // 규격 상자 목록
}
