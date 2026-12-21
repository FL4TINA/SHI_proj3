// 모델이 추천한 후보 자리를 적치장 위에 반투명 판으로 표시 (1번 후보는 주황, 나머지는 파랑).
using System.Collections.Generic;
using UnityEngine;

namespace Tetris.Api
{
    public class CandidateMarkers : MonoBehaviour
    {
        public float groundY = 0.05f;
        public Color bestColor = new Color(0.83f, 0.41f, 0.16f, 0.55f);
        public Color otherColor = new Color(0.15f, 0.49f, 0.88f, 0.35f);

        readonly List<GameObject> pool = new();
        Material bestMat, otherMat;

        void Awake()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
            bestMat = MakeMat(shader, bestColor);
            otherMat = MakeMat(shader, otherColor);
        }

        static Material MakeMat(Shader s, Color c)
        {
            var m = new Material(s) { color = c };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f); // URP 투명
            m.renderQueue = 3000;
            return m;
        }

        public void Show(Candidate[] candidates)
        {
            Clear();
            if (candidates == null) return;
            for (int i = 0; i < candidates.Length; i++)
            {
                var c = candidates[i];
                var go = i < pool.Count ? pool[i] : CreateQuad();
                go.SetActive(true);
                go.transform.position = new Vector3(c.x, groundY + 0.01f * (candidates.Length - i), c.z);
                go.transform.rotation = Quaternion.Euler(90, 0, 0);
                go.transform.localScale = new Vector3(c.width, c.length, 1);
                go.GetComponent<Renderer>().sharedMaterial = c.rank == 0 ? bestMat : otherMat;
                go.name = $"후보 {c.rank + 1} (점수 {c.score:0.00})";
            }
        }

        public void Clear()
        {
            foreach (var go in pool) go.SetActive(false);
        }

        GameObject CreateQuad()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            pool.Add(go);
            return go;
        }
    }
}
