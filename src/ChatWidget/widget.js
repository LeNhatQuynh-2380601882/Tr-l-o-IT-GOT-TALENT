/*
 * Khung chat Trợ lý AI – JavaScript thuần, nhúng vào web chủ bằng 1 thẻ <script>.
 *
 *   <script src="http://localhost:5080/widget/widget.js"
 *           data-api="http://localhost:5080"      (địa chỉ lõi AI)
 *           data-token-url="/api/ai-token"></script> (endpoint CỦA WEB CHỦ trả {token}; không có => Khách)
 *
 * - Token JWT do web chủ ký, gửi qua header Authorization. Widget KHÔNG gửi phòng ban / vai trò (lõi chỉ tin token).
 * - BR08: luôn hiện "đang trò chuyện với trợ lý AI"; báo rõ khi chuyển sang nhân viên thật.
 * - BR09: hiện lưu ý câu hỏi được xử lý bởi dịch vụ AI ở nước ngoài.
 * - Mọi nội dung hiển thị bằng textContent (không innerHTML) để tránh chèn mã.
 */
(function () {
  "use strict";
  var script = document.currentScript;
  // Mặc định: lõi AI chính là nơi phục vụ file widget.js này
  var API = ((script && script.getAttribute("data-api")) || (script && script.src ? new URL(script.src, location.href).origin : "http://localhost:5080")).replace(/\/$/, "");
  var TOKEN_URL = (script && script.getAttribute("data-token-url")) || "";
  var DEPARTMENTS = [
    ["kinh-doanh", "Phòng Kinh doanh"],
    ["nhan-su", "Phòng Nhân sự"],
    ["ky-thuat", "Phòng Kỹ thuật"]
  ];
  var DEPT_NAME = {};
  DEPARTMENTS.forEach(function (d) { DEPT_NAME[d[0]] = d[1]; });

  // ---------- Phiên chat: lưu trong sessionStorage của tab ----------
  var SESSION_KEY = "tro-ly-ai-session";
  function newSessionId() {
    var a = new Uint8Array(16);
    (window.crypto || window.msCrypto).getRandomValues(a);
    return "w_" + Array.prototype.map.call(a, function (b) { return ("0" + b.toString(16)).slice(-2); }).join("");
  }
  function sessionId() {
    var s = sessionStorage.getItem(SESSION_KEY);
    if (!s) { s = newSessionId(); sessionStorage.setItem(SESSION_KEY, s); }
    return s;
  }
  function resetSession() { sessionStorage.setItem(SESSION_KEY, newSessionId()); lastSeen = null; shown = {}; pendingGuest = []; list.textContent = ""; }

  // ---------- Token từ web chủ (mỗi lần gọi lấy mới vì token sống ngắn) ----------
  function getToken() {
    if (!TOKEN_URL) return Promise.resolve(null);
    return fetch(TOKEN_URL, { credentials: "include" })
      .then(function (r) { return r.ok ? r.json() : null; })
      .then(function (d) { return d && d.token ? d.token : null; })
      .catch(function () { return null; });
  }
  function api(path, options) {
    options = options || {};
    return getToken().then(function (token) {
      var headers = { "Content-Type": "application/json" };
      if (token) headers.Authorization = "Bearer " + token;
      return fetch(API + path, { method: options.method || "GET", headers: headers, body: options.body ? JSON.stringify(options.body) : undefined });
    });
  }

  // ---------- Giao diện ----------
  var style = document.createElement("style");
  style.textContent =
    ".tla-btn{position:fixed;right:20px;bottom:20px;z-index:2147483000;padding:12px 18px;border-radius:999px;border:0;background:#2563eb;color:#fff;font:600 15px system-ui,sans-serif;cursor:pointer;box-shadow:0 4px 14px rgba(0,0,0,.25)}" +
    ".tla-panel{position:fixed;right:20px;bottom:76px;z-index:2147483000;width:360px;max-width:calc(100vw - 40px);height:540px;max-height:calc(100vh - 100px);display:none;flex-direction:column;background:#fff;border-radius:14px;box-shadow:0 10px 40px rgba(0,0,0,.25);font:14px/1.45 system-ui,sans-serif;color:#111827;overflow:hidden}" +
    ".tla-panel.open{display:flex}" +
    ".tla-head{background:#2563eb;color:#fff;padding:10px 14px}" +
    ".tla-head b{font-size:15px}.tla-mode{font-size:12px;opacity:.95;margin-top:2px}" +
    ".tla-mode.human{background:#f59e0b;color:#111827;border-radius:6px;padding:3px 6px;display:inline-block}" +
    ".tla-note{font-size:11.5px;color:#6b7280;background:#f9fafb;border-bottom:1px solid #e5e7eb;padding:6px 14px}" +
    ".tla-list{flex:1;overflow-y:auto;padding:12px;display:flex;flex-direction:column;gap:8px}" +
    ".tla-msg{max-width:85%;padding:8px 11px;border-radius:12px;white-space:pre-wrap;word-wrap:break-word}" +
    ".tla-guest{align-self:flex-end;background:#2563eb;color:#fff;border-bottom-right-radius:4px}" +
    ".tla-ai{align-self:flex-start;background:#f3f4f6;border-bottom-left-radius:4px}" +
    ".tla-staff{align-self:flex-start;background:#fef3c7;border-bottom-left-radius:4px}" +
    ".tla-who{font-size:11px;color:#6b7280;margin-bottom:2px}" +
    ".tla-src{margin-top:6px;font-size:12px;color:#374151;border-top:1px dashed #d1d5db;padding-top:4px}" +
    ".tla-sys{align-self:center;font-size:12px;color:#92400e;background:#fffbeb;border:1px solid #fde68a;border-radius:8px;padding:5px 9px;text-align:center}" +
    ".tla-form{display:flex;gap:6px;padding:10px;border-top:1px solid #e5e7eb}" +
    ".tla-form textarea{flex:1;resize:none;height:40px;border:1px solid #d1d5db;border-radius:8px;padding:8px;font:inherit}" +
    ".tla-form button,.tla-hand button{border:0;border-radius:8px;background:#2563eb;color:#fff;padding:0 12px;font:600 13px system-ui,sans-serif;cursor:pointer}" +
    ".tla-form button:disabled{opacity:.5;cursor:default}" +
    ".tla-hand{display:flex;gap:6px;padding:0 10px 10px}.tla-hand select{flex:1;border:1px solid #d1d5db;border-radius:8px;padding:6px}" +
    ".tla-hand button{background:#f59e0b;color:#111827;padding:7px 10px}";
  document.head.appendChild(style);

  var btn = el("button", "tla-btn", "Trợ lý AI");
  var panel = el("div", "tla-panel");
  panel.setAttribute("role", "dialog");
  panel.setAttribute("aria-label", "Trợ lý AI");
  var head = el("div", "tla-head");
  head.appendChild(el("b", "", "Trợ lý AI"));
  var mode = el("div", "tla-mode", "Bạn đang trò chuyện với trợ lý AI, không phải nhân viên."); // BR08
  head.appendChild(mode);
  var note = el("div", "tla-note", "Câu hỏi được xử lý bằng dịch vụ AI (Google Gemini) đặt ở nước ngoài. Đừng nhập thông tin cá nhân."); // BR09
  var list = el("div", "tla-list");
  list.setAttribute("aria-live", "polite");
  var form = el("form", "tla-form");
  var input = document.createElement("textarea");
  input.placeholder = "Nhập câu hỏi…";
  input.maxLength = 1000;
  var send = el("button", "", "Gửi");
  send.type = "submit";
  form.appendChild(input);
  form.appendChild(send);
  var hand = el("div", "tla-hand");
  var deptSelect = document.createElement("select");
  DEPARTMENTS.forEach(function (d) { var o = document.createElement("option"); o.value = d[0]; o.textContent = d[1]; deptSelect.appendChild(o); });
  var handBtn = el("button", "", "Gặp nhân viên");
  handBtn.type = "button";
  hand.appendChild(deptSelect);
  hand.appendChild(handBtn);
  [head, note, list, form, hand].forEach(function (n) { panel.appendChild(n); });
  document.body.appendChild(btn);
  document.body.appendChild(panel);

  function el(tag, cls, text) {
    var e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text) e.textContent = text;
    return e;
  }

  var shown = {};       // id tin nhắn đã hiện
  var lastSeen = null;  // thời điểm tin mới nhất đã nhận
  var handoffStatus = null;
  var pendingGuest = []; // câu đã hiện ngay khi gõ, chờ khớp với bản lưu trên lõi để không hiện 2 lần
  var pollTimer = null;

  function addMessage(sender, text, sources, id) {
    if (id && shown[id]) return;
    if (id) shown[id] = true;
    var box = el("div", "tla-msg " + (sender === "guest" ? "tla-guest" : sender === "staff" ? "tla-staff" : "tla-ai"));
    if (sender !== "guest") box.appendChild(el("div", "tla-who", sender === "staff" ? "Nhân viên" : "Trợ lý AI"));
    box.appendChild(document.createTextNode(text));
    if (sources && sources.length) {
      var s = el("div", "tla-src", "Nguồn: " + sources.map(function (x) { return x.documentTitle + " › " + x.heading; }).join("; "));
      box.appendChild(s);
    }
    list.appendChild(box);
    list.scrollTop = list.scrollHeight;
  }
  function addSystem(text) { list.appendChild(el("div", "tla-sys", text)); list.scrollTop = list.scrollHeight; }

  function setMode(status, dept) {
    handoffStatus = status;
    if (status === "in_progress") {
      mode.textContent = "Bạn đang trò chuyện với NHÂN VIÊN THẬT của " + (DEPT_NAME[dept] || "phòng phụ trách") + ".";
      mode.className = "tla-mode human";
    } else if (status === "open") {
      mode.textContent = "Đang chờ nhân viên nhận (tối đa 10 phút). Trợ lý AI tạm dừng trả lời.";
      mode.className = "tla-mode human";
    } else {
      mode.textContent = "Bạn đang trò chuyện với trợ lý AI, không phải nhân viên.";
      mode.className = "tla-mode";
    }
    handBtn.disabled = status === "open" || status === "in_progress";
    schedulePoll();
  }

  // Lấy tin mới (lịch sử + tin nhân viên + thông báo chuyển người thật)
  function refresh() {
    var q = lastSeen ? "?after=" + encodeURIComponent(lastSeen) : "";
    return api("/api/chat/" + encodeURIComponent(sessionId()) + "/messages" + q)
      .then(function (r) {
        if (r.status === 403) { resetSession(); return null; } // phiên của người dùng khác (đổi tài khoản)
        return r.ok ? r.json() : null;
      })
      .then(function (d) {
        if (!d) return;
        (d.messages || []).forEach(function (m) {
          lastSeen = m.createdAt;
          if (m.sender === "guest" && pendingGuest.length && pendingGuest[0] === m.content) {
            pendingGuest.shift(); shown[m.id] = true; return;
          }
          addMessage(m.sender, m.content, null, m.id);
        });
        var h = d.handoff;
        var status = h && (h.status === "open" || h.status === "in_progress") ? h.status : null;
        if (status !== handoffStatus) setMode(status, h && h.departmentCode);
      })
      .catch(function () {});
  }
  function schedulePoll() {
    clearInterval(pollTimer);
    if (!panel.classList.contains("open")) return;
    pollTimer = setInterval(refresh, handoffStatus ? 3000 : 15000);
  }

  function ask(text, retried) {
    send.disabled = true;
    return api("/api/chat/ask", { method: "POST", body: { sessionId: sessionId(), message: text } })
      .then(function (r) {
        if (r.status === 403 && !retried) { resetSession(); return ask(text, true); }
        return r.json().then(function (d) { return { ok: r.ok, status: r.status, d: d }; });
      })
      .then(function (res) {
        if (!res || res.d === undefined) return;
        if (!res.ok) { addSystem(res.d && res.d.error ? res.d.error : "Không gửi được câu hỏi (lỗi " + res.status + ")."); return; }
        var d = res.d;
        if (d.handoffActive) { addSystem("Tin nhắn đã chuyển tới nhân viên."); return refresh(); }
        addMessage("ai", d.answer, d.sources, d.messageId);
        return refresh();
      })
      .catch(function () { addSystem("Không kết nối được tới Trợ lý AI."); })
      .then(function () { send.disabled = false; });
  }

  form.addEventListener("submit", function (e) {
    e.preventDefault();
    var text = input.value.trim();
    if (!text) return;
    input.value = "";
    addMessage("guest", text);
    pendingGuest.push(text);
    ask(text);
  });
  input.addEventListener("keydown", function (e) {
    if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); form.requestSubmit ? form.requestSubmit() : form.dispatchEvent(new Event("submit")); }
  });
  handBtn.addEventListener("click", function () {
    api("/api/chat/handoff", { method: "POST", body: { sessionId: sessionId(), departmentCode: deptSelect.value } })
      .then(function (r) { return r.json().then(function (d) { return { ok: r.ok, d: d }; }); })
      .then(function (res) {
        if (!res.ok) { addSystem(res.d && res.d.error ? res.d.error : "Hãy hỏi ít nhất 1 câu trước khi gặp nhân viên."); return; }
        addSystem("Đã gửi yêu cầu gặp nhân viên " + (DEPT_NAME[res.d.departmentCode] || "") + ".");
        setMode(res.d.status, res.d.departmentCode);
      })
      .catch(function () { addSystem("Không gửi được yêu cầu."); });
  });
  // Lấy câu thông báo quyền riêng tư theo nguồn AI lõi đang dùng; lỗi thì giữ câu mặc định.
  api("/api/chat/status")
    .then(function (r) { return r.ok ? r.json() : null; })
    .then(function (s) { if (s && s.privacyNotice) note.textContent = s.privacyNotice; })
    .catch(function () {});

  btn.addEventListener("click", function () {
    panel.classList.toggle("open");
    if (panel.classList.contains("open")) { refresh(); input.focus(); }
    schedulePoll();
  });
})();
