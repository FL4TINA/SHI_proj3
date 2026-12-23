# 웹 빌드 폴더 → 더블클릭으로 열리는 HTML 파일 하나 (서버 · 인터넷 필요 없음, 내부망용)
# 사용: python tools/web/make_single_html.py <웹 빌드 폴더 (index.html이 있는 곳)> <출력.html> [StreamingAssets 안 파일 …]
import sys, re, base64, os, hashlib
src, out = sys.argv[1], sys.argv[2]
assets = sys.argv[3:] or ['shipyard/site_plan_v0.5.json']
rd = lambda p: open(os.path.join(src, p), 'rb').read()
b64 = lambda p: base64.b64encode(rd(p)).decode()
html = rd('index.html').decode('utf-8').replace('\r\n', '\n')
def sub(a, b):
    global html
    assert html.count(a) == 1, (html.count(a), a); html = html.replace(a, b)
css = rd('TemplateData/style.css').decode('utf-8')
css = re.sub(r"url\('([^']+)'\)", lambda m: f"url('data:image/png;base64,{b64('TemplateData/' + m[1])}')", css)
sub('<link rel="stylesheet" href="TemplateData/style.css">', f'<style>{css}</style>')
sub('<link rel="shortcut icon" href="TemplateData/favicon.ico">', f'<link rel="shortcut icon" href="data:image/x-icon;base64,{b64("TemplateData/favicon.ico")}">')
files = {}
for k in ('data', 'framework', 'code'):
    m = re.search(k + r'Url: buildUrl \+ "/([^"?]+)(?:\?[^"]*)?"', html); files['Build/' + m[1]] = 'Build/' + m[1]
for a in assets: files['StreamingAssets/' + a] = 'StreamingAssets/' + a
data = ''.join(f'<script type="text/plain" data-file="{k}">{b64(p)}</script>\n' for k, p in files.items())
# 파일 요청을 HTML 안에 든 내용으로 돌려줌. 안 든 파일은 404 (밖으로 나가는 요청 없음)
shim = '''<script>
(function () {
  var BASE = "https://offline.invalid/";
  function bytes(name) {
    var el = document.querySelector('script[data-file="' + name + '"]');
    if (!el) return null;
    var s = atob(el.textContent), n = s.length, a = new Uint8Array(n);
    for (var i = 0; i < n; i++) a[i] = s.charCodeAt(i);
    return a;
  }
  var real = window.fetch.bind(window);
  window.fetch = function (req, opt) {
    var url = typeof req === "string" ? req : req.url || String(req);
    if (/^(blob|data):/.test(url)) return real(req, opt);
    if (url.indexOf(BASE) !== 0) { console.warn("[offline] blocked " + url); return Promise.resolve(new Response(null, { status: 404 })); }
    var name = decodeURIComponent(url.slice(BASE.length).split("?")[0]), a = bytes(name);
    if (!a) { console.warn("[offline] missing " + name); return Promise.resolve(new Response(null, { status: 404 })); }
    var type = /\\.json$/.test(name) ? "application/json" : "application/octet-stream";
    var r = new Response(a, { status: 200, headers: { "Content-Type": type, "Content-Length": String(a.length) } });
    Object.defineProperty(r, "url", { value: url });
    return Promise.resolve(r);
  };
})();
</script>
'''
html = html.replace('var buildUrl = "Build";', 'var buildUrl = "https://offline.invalid/Build";')
html = html.replace('streamingAssetsUrl: "StreamingAssets"', 'streamingAssetsUrl: "https://offline.invalid/StreamingAssets"')
assert html.count('offline.invalid') == 2
loader = rd('Build/Shipyard.loader.js').decode('utf-8')
assert '</script' not in loader.lower()
html = re.sub(r'\n\s*var loaderUrl = [^\n]*', '', html, count=1)
sub('script.src = loaderUrl;', 'script.src = URL.createObjectURL(new Blob([document.getElementById("unity-loader").textContent], { type: "application/javascript" }));')
i = html.index('<script>')   # 첫 실행 스크립트 앞
html = html[:i] + data + f'<script type="text/plain" id="unity-loader">{loader}</script>\n' + shim + html[i:]
sub('<title>Unity Web Player | SHI_Proj3</title>', '<title>가상 조선소 블록 적치장</title>')
# 주소에 내용 해시를 넣음: 유니티 캐시(IndexedDB)가 주소로 기억해서, 새 파일로 바꿔도 옛 데이터를 쓰는 것을 막음
html = html.replace('https://offline.invalid/', 'https://offline.invalid/' + hashlib.sha256(data.encode()).hexdigest()[:12] + '/')
open(out, 'w', encoding='utf-8', newline='\n').write(html)
print(out, round(os.path.getsize(out) / 1e6, 1), 'MB', list(files))
