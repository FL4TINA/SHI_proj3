// Unity(WebGL) → 웹 페이지(React)로 상태를 알린다. react-unity-webgl 이 없는 페이지에서는 아무 일도 하지 않는다
mergeInto(LibraryManager.library, {
  ShipyardNotifyWeb: function (namePtr, jsonPtr) {
    var name = UTF8ToString(namePtr), json = UTF8ToString(jsonPtr);
    try {
      if (typeof window.dispatchReactUnityEvent === "function") window.dispatchReactUnityEvent(name, json);
    } catch (e) {
      console.warn("[ShipyardApi] web event failed", e);
    }
  }
});
