window.museumSpaceDownload = (fileName, contentType, base64) => {
    const binary = atob(base64);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
    const blob = new Blob([bytes], { type: contentType || "application/octet-stream" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName || "download";
    document.body.appendChild(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
};

window.museumSpaceSession = {
    get: () => {
        const token = sessionStorage.getItem("museumSpaceToken");
        const userType = sessionStorage.getItem("museumSpaceUserType");
        return token && userType ? { token, userType } : null;
    },
    set: (token, userType) => {
        sessionStorage.setItem("museumSpaceToken", token);
        sessionStorage.setItem("museumSpaceUserType", userType);
    },
    clear: () => {
        sessionStorage.removeItem("museumSpaceToken");
        sessionStorage.removeItem("museumSpaceUserType");
    }
};

window.museumSpaceLoadPresentation = (iframe, base64) => {
    const send = () => iframe.contentWindow?.postMessage({ type: "load", base64 }, "*");
    if (iframe.contentDocument?.readyState === "complete") send();
    else iframe.addEventListener("load", send, { once: true });
};

window.museumSpaceHlsInstances = new WeakMap();
window.museumSpacePlayHls = (video, id, token) => {
    if (!window.Hls || !window.Hls.isSupported()) {
        video.dataset.playbackError = "HLS playback is not supported in this browser.";
        return false;
    }
    const hls = new window.Hls({
        xhrSetup: xhr => xhr.setRequestHeader("token", token),
        enableWorker: true
    });
    hls.loadSource(`/api/MediaFile/hls/${id}/master.m3u8`);
    hls.attachMedia(video);
    hls.on(window.Hls.Events.ERROR, (_event, data) => {
        if (data.fatal) video.dataset.playbackError = data.details || "Playback error";
    });
    window.museumSpaceHlsInstances.set(video, hls);
    return true;
};
window.museumSpaceStopHls = video => {
    const hls = window.museumSpaceHlsInstances.get(video);
    if (hls) hls.destroy();
    window.museumSpaceHlsInstances.delete(video);
    video.removeAttribute("src");
    video.load();
};
