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
