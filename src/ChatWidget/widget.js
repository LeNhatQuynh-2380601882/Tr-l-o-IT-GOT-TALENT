(function () {
  const scriptTag = document.currentScript;
  const apiBase = (scriptTag && scriptTag.getAttribute("data-api")) || "http://localhost:5080";
  const tokenEndpoint = (scriptTag && scriptTag.getAttribute("data-token-url")) || "/api/ai-token";

  const btn = document.createElement("button");
  btn.textContent = "Trợ lý AI";
  btn.style.cssText =
    "position:fixed;right:20px;bottom:20px;z-index:9999;padding:12px 18px;border-radius:999px;border:none;background:#2563eb;color:#fff;font-weight:600;cursor:pointer;box-shadow:0 4px 12px rgba(0,0,0,.2);";

  btn.addEventListener("click", async () => {
    const msg = window.prompt("Nhập câu hỏi cho Trợ lý AI:");
    if (!msg) return;

    let hostToken = null;
    try {
      const tokenRes = await fetch(tokenEndpoint, { credentials: "include" });
      if (tokenRes.ok) {
        const data = await tokenRes.json();
        hostToken = data.token || null;
      }
    } catch (_) {
      // Guest mode if host token endpoint is not available
    }

    const res = await fetch(`${apiBase}/api/chat/ask`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        sessionId: "demo-session",
        message: msg,
        hostToken
      })
    });
    const data = await res.json();
    window.alert(data.answer || "Chưa nhận được phản hồi.");
  });

  document.body.appendChild(btn);
})();
