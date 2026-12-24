// Unity → React. WebBridge.cs의 [DllImport("__Internal")] SendAction과 이름이 같아야 합니다.
// React 쪽은 react-unity-webgl의 addEventListener("OnAction", handler)로 받습니다.
mergeInto(LibraryManager.library, {
  SendAction: function (jsonPtr) {
    var json = UTF8ToString(jsonPtr);
    if (typeof window.dispatchReactUnityEvent === 'function') {
      window.dispatchReactUnityEvent('OnAction', json);
    } else {
      console.warn('[Bridge] React가 연결되지 않아 요청을 보내지 못했습니다:', json);
    }
  },
});
