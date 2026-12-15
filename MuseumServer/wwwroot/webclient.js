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

window.museumSpaceLogin = async (userType, password) => {
    const response = await fetch(new URL("api/Session/register", document.baseURI), {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ userType, password }),
        credentials: "same-origin"
    });

    let result = null;
    try { result = await response.json(); } catch { }
    if (!response.ok) {
        return {
            success: false,
            message: result?.message || `HTTP ${response.status}`,
            token: null,
            userType: null
        };
    }

    return {
        success: true,
        message: "",
        token: result?.token || null,
        userType: result?.userType || userType
    };
};

window.museumSpaceLoadPresentation = (iframe, base64) => {
    const send = () => iframe.contentWindow?.postMessage({ type: "load", base64 }, "*");
    if (iframe.contentDocument?.readyState === "complete") send();
    else iframe.addEventListener("load", send, { once: true });
};

window.museumSpaceHlsInstances = new WeakMap();
window.museumSpaceEnsureHls = async () => {
    if (window.Hls) return true;
    if (!window.museumSpaceHlsLoadPromise) {
        window.museumSpaceHlsLoadPromise = new Promise(resolve => {
            const script = document.createElement("script");
            script.src = "https://unpkg.com/hls.js@1.7.5/dist/hls.min.js";
            script.crossOrigin = "anonymous";
            script.onload = () => resolve(!!window.Hls);
            script.onerror = () => resolve(false);
            document.head.appendChild(script);
        });
    }
    return await window.museumSpaceHlsLoadPromise;
};
window.museumSpacePlayHls = async (video, id, token) => {
    if (!video) return "unsupported";
    if (!window.Hls && !await window.museumSpaceEnsureHls()) return "missing";
    if (!window.Hls.isSupported()) return "unsupported";
    window.museumSpaceStopHls(video);
    const status = document.getElementById("video-playback-status");
    if (status) status.textContent = "Подключение к видеопотоку…";
    let networkRecoveries = 0;
    let mediaRecoveries = 0;
    const hls = new window.Hls({
        xhrSetup: xhr => xhr.setRequestHeader("token", token),
        enableWorker: true,
        backBufferLength: 30,
        maxBufferLength: 30,
        manifestLoadingMaxRetry: 3,
        fragLoadingMaxRetry: 4
    });
    hls.loadSource(new URL(`api/MediaFile/hls/${id}/master.m3u8`, document.baseURI).toString());
    hls.attachMedia(video);
    hls.on(window.Hls.Events.MANIFEST_PARSED, () => {
        if (status) status.textContent = "";
    });
    hls.on(window.Hls.Events.ERROR, (_event, data) => {
        if (!data.fatal) return;
        if (status) status.textContent = "Ошибка воспроизведения: " + (data.details || data.type || "неизвестная ошибка");
        if (data.type === window.Hls.ErrorTypes.NETWORK_ERROR && networkRecoveries < 1) {
            networkRecoveries++;
            hls.startLoad();
        } else if (data.type === window.Hls.ErrorTypes.MEDIA_ERROR && mediaRecoveries < 1) {
            mediaRecoveries++;
            hls.recoverMediaError();
        } else {
            hls.destroy();
        }
    });
    window.museumSpaceHlsInstances.set(video, hls);
    return "started";
};
window.museumSpaceStopHls = video => {
    if (!video) return;
    const hls = window.museumSpaceHlsInstances.get(video);
    if (hls) hls.destroy();
    window.museumSpaceHlsInstances.delete(video);
    video.pause();
    video.removeAttribute("src");
    video.load();
    const status = document.getElementById("video-playback-status");
    if (status) status.textContent = "";
};

window.museumSpaceFetchResponse = async (endpoint, token, options = {}) => {
    const headers = new Headers(options.headers || {});
    if (token) headers.set("token", token);
    const normalizedEndpoint = endpoint.startsWith("/") ? endpoint.slice(1) : endpoint;
    const requestUrl = new URL(normalizedEndpoint, document.baseURI);
    const response = await fetch(requestUrl, {
        method: options.method || "GET",
        headers,
        body: options.body === undefined ? undefined : JSON.stringify(options.body),
        credentials: "same-origin"
    });
    if (!response.ok) {
        let message = `HTTP ${response.status}`;
        try {
            const error = await response.clone().json();
            if (error.message) message = error.message;
        } catch { }
        throw new Error(message);
    }
    return response;
};
window.museumSpaceFetchObjectUrl = async (endpoint, token, contentType, method = "GET", payload = null) => {
    const options = { method };
    if (method === "POST") {
        options.headers = { "Content-Type": "application/json" };
        options.body = payload;
    }
    const response = await window.museumSpaceFetchResponse(endpoint, token, options);
    const blob = await response.blob();
    const typedBlob = contentType && contentType !== "image/*"
        ? new Blob([blob], { type: contentType })
        : blob;
    return URL.createObjectURL(typedBlob);
};
window.museumSpaceFetchText = async (endpoint, token) => {
    const response = await window.museumSpaceFetchResponse(endpoint, token);
    return await response.text();
};
window.museumSpaceGetDownloadFileName = response => {
    const disposition = response.headers.get("Content-Disposition") || "";
    const encodedName = disposition.match(/filename\*=UTF-8''([^;]+)/i);
    if (encodedName) {
        try { return decodeURIComponent(encodedName[1].trim().replace(/^"|"$/g, "")); }
        catch { }
    }

    const plainName = disposition.match(/filename\s*=\s*(?:"([^"]+)"|([^;]+))/i);
    return plainName ? (plainName[1] || plainName[2] || "").trim() : "";
};

window.museumSpaceDownloadApi = async (endpoint, token, fileName, contentType, method = "GET", payload) => {
    const headers = {};
    if (method === "POST") headers["Content-Type"] = "application/json";
    const body = method === "POST" && payload != null ? payload : undefined;
    const response = await window.museumSpaceFetchResponse(endpoint, token, { method, headers, body });
    const blob = await response.blob();
    const finalBlob = contentType ? new Blob([blob], { type: contentType }) : blob;
    const url = URL.createObjectURL(finalBlob);
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName || window.museumSpaceGetDownloadFileName(response) || "download";
    document.body.appendChild(link);
    link.click();
    link.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 30000);
};
window.museumSpaceDownloadObjectUrl = (url, fileName) => {
    if (!url) return;
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName || "download.pdf";
    document.body.appendChild(link);
    link.click();
    link.remove();
};
window.museumSpaceRevokeObjectUrl = url => {
    if (url && url.startsWith("blob:")) URL.revokeObjectURL(url);
};
window.museumSpaceLoadPresentationFromApi = async (iframe, endpoint, token) => {
    if (!iframe) throw new Error("Не найдено окно просмотра презентации.");
    if (iframe.contentDocument?.readyState !== "complete") {
        await new Promise(resolve => iframe.addEventListener("load", resolve, { once: true }));
    }
    const response = await window.museumSpaceFetchResponse(endpoint, token);
    const buffer = await response.arrayBuffer();
    let binary = "";
    const bytes = new Uint8Array(buffer);
    const chunkSize = 0x8000;
    for (let offset = 0; offset < bytes.length; offset += chunkSize) {
        binary += String.fromCharCode(...bytes.subarray(offset, Math.min(offset + chunkSize, bytes.length)));
    }
    const base64 = btoa(binary);
    iframe.contentWindow?.postMessage({ type: "load", base64 }, "*");
};

window.museumSpacePreviewPlayers = new WeakMap();
window.museumSpaceInitVideoHoverPreviews = token => {
    document.querySelectorAll(".catalog-video-preview[data-video-id]").forEach(video => {
        if (video.dataset.previewBound === "true") return;
        video.dataset.previewBound = "true";
        let hls = null;
        const stop = () => {
            if (hls) {
                hls.destroy();
                hls = null;
            }
            video.pause();
            video.removeAttribute("src");
            video.load();
        };
        video.addEventListener("mouseenter", async () => {
            if (video.dataset.processing === "true" || !video.dataset.videoId) return;
            if (!await window.museumSpaceEnsureHls() || !window.Hls.isSupported()) return;
            stop();
            hls = new window.Hls({
                enableWorker: true,
                maxBufferLength: 8,
                backBufferLength: 0,
                xhrSetup: xhr => xhr.setRequestHeader("token", token)
            });
            hls.loadSource(new URL(`api/MediaFile/hls/${video.dataset.videoId}/master.m3u8`, document.baseURI).toString());
            hls.attachMedia(video);
            hls.on(window.Hls.Events.MANIFEST_PARSED, () => {
                video.play().catch(() => {});
            });
            hls.on(window.Hls.Events.ERROR, (_event, data) => {
                if (data.fatal) stop();
            });
            window.museumSpacePreviewPlayers.set(video, hls);
        });
        video.addEventListener("mouseleave", stop);
        video.addEventListener("ended", () => { video.currentTime = 0; video.play().catch(() => {}); });
    });
};

window.museumSpaceLoadVideoPlayer = async (iframe, id, token, title, poster) => {
    if (!iframe) return "missing";
    if (iframe.contentDocument?.readyState !== "complete") {
        await new Promise(resolve => iframe.addEventListener("load", resolve, { once: true }));
    }
    const hlsSrc = new URL(`api/MediaFile/hls/${id}/master.m3u8`, document.baseURI).toString();
    iframe.contentWindow?.postMessage({
        type: "museum-video-load",
        src: "",
        hlsSrc,
        hlsToken: token,
        title: title || "",
        poster: poster || ""
    }, window.location.origin);
    return "started";
};
window.museumSpaceStopVideoPlayer = iframe => {
    iframe?.contentWindow?.postMessage({ type: "museum-video-stop" }, window.location.origin);
};

window.museumSpaceFullscreen = async element => {
    if (!element) return false;
    const target = element.requestFullscreen || element.webkitRequestFullscreen;
    if (!target) return false;
    await target.call(element);
    return true;
};

window.addEventListener("message", event => {
    if (event.origin !== window.location.origin || event.data?.type !== "museum-presentation-event") return;
    const value = event.data.value;
    if (typeof value !== "string" || !value.startsWith("presentation:link:")) return;
    const rawUrl = value.slice("presentation:link:".length);
    try {
        const url = new URL(rawUrl, window.location.href);
        if (!["http:", "https:", "mailto:"].includes(url.protocol)) return;
        window.open(url.href, "_blank", "noopener,noreferrer");
    } catch { }
});
\nwindow.museumSpaceScrollTo = id => {\n    document.getElementById(id)?.scrollIntoView({ behavior: "smooth", block: "start" });\n};\n