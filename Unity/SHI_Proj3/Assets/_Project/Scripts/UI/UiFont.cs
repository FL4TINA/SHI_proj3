using UnityEngine;

/// <summary>
/// IMGUI(OnGUI) 패널에 한글 글꼴을 입힌다. 각 OnGUI 맨 앞에서 UiFont.Apply() 한 줄.
///
/// 왜 필요한가: 에디터에서는 IMGUI 기본 글꼴이 없는 글자를 OS 글꼴로 대신 그려서 한글이 보이지만,
/// WebGL 빌드에는 OS 글꼴이 없어서 한글이 통째로 빠진다. 글꼴 파일을 빌드에 넣고 직접 지정해야 한다.
///
/// 글꼴: Pretendard Regular (SIL OFL 1.1, 재배포 가능). Resources/Fonts에 둬야 코드에서 이름으로 불러올 수 있다.
/// 다른 굵기(Light/Medium/SemiBold)는 Art/Fonts에 있다. Resources 밖이라 쓰지 않으면 빌드에 안 들어간다.
/// 동적 글꼴(Dynamic)이라 쓰는 글자만 그때그때 텍스처에 그린다.
/// </summary>
public static class UiFont
{
    const string ResourcePath = "Fonts/Pretendard-Regular";

    static Font font;
    static bool tried;

    public static Font Font
    {
        get
        {
            if (!tried)
            {
                tried = true;
                font = Resources.Load<Font>(ResourcePath);
                if (font == null) Debug.LogWarning($"UiFont: Resources/{ResourcePath} 글꼴이 없음 → 기본 글꼴 (WebGL에서 한글 안 보임)");
            }
            return font;
        }
    }

    /// <summary>OnGUI 안에서만 부른다 (GUI.skin은 OnGUI 밖에서 쓸 수 없다)</summary>
    public static void Apply()
    {
        Font f = Font;
        if (f != null && GUI.skin.font != f) GUI.skin.font = f;
    }
}
