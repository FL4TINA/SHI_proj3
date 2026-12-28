using UnityEditor;
using UnityEngine;

/// <summary>
/// 점검 드론·스테이션 FBX (blender/drone.blend에서 내보냄) 임포트 규칙. CLAUDE.md 에셋 규칙과 같다:
/// Scale Factor 1, Convert Units 켬, Bake Axis Conversion 끔, 카메라·라이트·애니메이션 끔,
/// 재질은 이름이 같은 Art/Materials/*.mat로 연결 (위 폴더로 올라가며 찾기). UV는 BoxUvPostprocessor가 만든다.
/// </summary>
public class ShipyardDroneImport : AssetPostprocessor
{
    public const string DroneFbx = "Assets/_Project/Art/Models/SM_InspectionDrone.fbx";
    public const string DockFbx = "Assets/_Project/Art/Models/SM_DroneDock.fbx";

    void OnPreprocessModel()
    {
        if (assetPath != DroneFbx && assetPath != DockFbx) return;
        var mi = (ModelImporter)assetImporter;
        mi.globalScale = 1f;
        mi.useFileScale = true;
        mi.bakeAxisConversion = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.importAnimation = false;
        mi.animationType = ModelImporterAnimationType.None;
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        mi.materialName = ModelImporterMaterialName.BasedOnMaterialName;
        mi.materialSearch = ModelImporterMaterialSearch.RecursiveUp;
        mi.isReadable = false;
    }
}
