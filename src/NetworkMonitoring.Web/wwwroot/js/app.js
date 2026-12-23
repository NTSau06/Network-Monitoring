const state = {
  user: null,
  activeTab: "overview",
  summary: null,
  devices: [],
  alerts: [],
  agents: [],
  selectedDeviceId: null,
  selectedAgentId: null,
  selectedTopoNode: null,
  topoNodes: [],
  topoPulsePhase: 0,
  lastLanScan: null,
  ws: null,
  wsConnected: false,
  wsReconnectTimer: null,
  fallbackTimer: null
};

const TAB_META = {
  overview: { title: "Tổng quan Hệ thống Mạng", sub: "Trung tâm Giám sát & Điều hành Mạng Thời gian thực (SignalR Live)" },
  topology: { title: "Bản đồ Sơ đồ Mạng (Topology Map)", sub: "Trực quan hóa kết nối thời gian thực giữa Máy chủ, Thiết bị & Remote Agents" },
  devices:  { title: "Quản lý Thiết bị & Dịch vụ", sub: "Thêm, chỉnh sửa, tạm dừng/tiếp tục, kiểm tra tức thời và xuất báo cáo CSV / PDF" },
  lan:      { title: "Quét Mạng LAN Tự Động", sub: "Phát hiện thiết bị chung Wi-Fi/LAN (.1 – .254), đọc MAC ARP, đo Jitter & Loss" },
  agents:   { title: "Máy tính / Server Từ Xa (Remote Agents)", sub: "Thu thập & vẽ biểu đồ lịch sử % CPU, RAM và băng thông mạng thực RX/TX" },
  tools:    { title: "Bộ Công cụ Chẩn đoán Mạng (5-trong-1)", sub: "Quick Probe, DNS & SSL, Traceroute Hop-by-Hop, GeoIP/ISP và TCP Port Scanner" },
  alerts:   { title: "Nhật ký Cảnh báo, Audit Log & Báo cáo", sub: "Theo dõi sự cố, nhật ký thao tác quản trị và xuất báo cáo CSV / PDF" },
  settings: { title: "Cài đặt Hệ thống, Webhook & Telegram Bot", sub: "Cấu hình chu kỳ quét động và kênh gửi cảnh báo tức thời về Discord / Telegram" }
};

const $ = (id) => document.getElementById(id);
const isAdmin = () => state.user?.role === "Admin";

function showToast(msg, type = "info") {
  const box = $("toastContainer");
  const el = document.createElement("div");
  el.className = `toast ${type}`;
  el.textContent = msg;
  box.appendChild(el);
  setTimeout(() => { el.style.opacity = "0"; setTimeout(() => el.remove(), 220); }, 3500);
}

function fmtTime(iso) { return iso ? new Date(iso).toLocaleTimeString("vi-VN", { hour12: false }) : "-"; }
function fmtDateTime(iso) { return iso ? new Date(iso).toLocaleString("vi-VN", { hour12: false }) : "-"; }
function fmtBytes(bytes) {
  if (!bytes || bytes < 1024) return `${bytes || 0} B`;
  const u = ["KB", "MB", "GB", "TB"]; let v = bytes / 1024, i = 0;
  while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; }
  return `${v.toFixed(1)} ${u[i]}`;
}
function fmtUptime(sec) {
  if (!sec || sec < 60) return `${sec || 0}s`;
  const d = Math.floor(sec / 86400), h = Math.floor((sec % 86400) / 3600), m = Math.floor((sec % 3600) / 60);
  return d > 0 ? `${d}d ${h}h` : h > 0 ? `${h}h ${m}m` : `${m}m`;
}
function qualityClass(l) {
  if (!l) return "q-neutral";
  if (l.includes("Xuất sắc") || l.includes("Hợp lệ")) return "q-excellent";
  if (l.includes("Tốt") || l.includes("ARP")) return "q-good";
  if (l.includes("Trung bình") || l.includes("Sắp hết")) return "q-fair";
  if (l.includes("Kém") || l.includes("Mất") || l.includes("Lỗi") || l.includes("Đã hết")) return "q-poor";
  return "q-neutral";
}
function meterClass(p) { return p >= 85 ? "crit" : p >= 65 ? "warn" : ""; }
function escapeHtml(s) { return String(s ?? "").replace(/[&<>"']/g, m => ({ "&":"&amp;","<":"&lt;",">":"&gt;","\"":"&quot;","'":"&#39;" })[m]); }
function escapeJs(s) { return String(s ?? "").replace(/\\/g, "\\\\").replace(/'/g, "\\'"); }

// ==================== AUTH & RBAC ====================
async function checkAuthAndBoot() {
  try {
    const res = await fetch("/api/auth/me");
    const me = await res.json();
    if (me.authenticated) {
      enterAuthenticatedApp(me);
    } else {
      showLoginGate();
    }
  } catch {
    showLoginGate();
  }
}

function showLoginGate() {
  disconnectSignalR();
  if (state.fallbackTimer) { clearInterval(state.fallbackTimer); state.fallbackTimer = null; }
  state.user = null;
  document.body.classList.remove("role-admin", "role-viewer");
  $("appShell").classList.add("hidden");
  $("loginOverlay").classList.remove("hidden");
}

function enterAuthenticatedApp(user) {
  state.user = user;
  document.body.classList.toggle("role-admin", user.role === "Admin");
  document.body.classList.toggle("role-viewer", user.role !== "Admin");

  $("userDisplayName").textContent = user.displayName || user.username;
  const rb = $("userRoleBadge");
  rb.textContent = user.role;
  rb.className = `role-chip role-${user.role}`;

  $("loginOverlay").classList.add("hidden");
  $("appShell").classList.remove("hidden");

  if (!isAdmin() && state.activeTab === "settings") switchTab("overview");

  fetch("/api/monitoring/lan-scan/last").then(r => r.status === 200 ? r.json() : null).then(d => {
    if (d) { state.lastLanScan = d; renderLanScanTable(d); }
  }).catch(() => {});

  fetchSummary();
  connectSignalR();

  // Safety fallback poll only when SignalR is disconnected
  if (state.fallbackTimer) clearInterval(state.fallbackTimer);
  state.fallbackTimer = setInterval(() => {
    if (!state.wsConnected && state.user) fetchSummary();
  }, 10000);
}

$("btnFillAdmin").addEventListener("click", () => { $("loginUser").value = "admin"; $("loginPass").value = "admin123"; });
$("btnFillViewer").addEventListener("click", () => { $("loginUser").value = "viewer"; $("loginPass").value = "viewer123"; });

$("loginForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const errEl = $("loginError");
  errEl.classList.add("hidden");
  $("btnLoginSubmit").disabled = true;
  try {
    const res = await fetch("/api/auth/login", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ username: $("loginUser").value.trim(), password: $("loginPass").value })
    });
    const data = await res.json();
    if (!res.ok) {
      errEl.textContent = data.message || "Đăng nhập thất bại.";
      errEl.classList.remove("hidden");
      return;
    }
    showToast(`Chào mừng ${data.displayName}!`, "ok");
    enterAuthenticatedApp(data);
  } catch (err) {
    errEl.textContent = `Lỗi kết nối: ${err.message}`;
    errEl.classList.remove("hidden");
  } finally {
    $("btnLoginSubmit").disabled = false;
  }
});

$("btnLogout").addEventListener("click", async () => {
  await fetch("/api/auth/logout", { method: "POST" }).catch(() => {});
  showToast("Đã đăng xuất khỏi hệ thống.", "info");
  showLoginGate();
});

// ==================== NATIVE SIGNALR WEBSOCKET CLIENT ====================
const RS = "\x1e"; // SignalR JSON record separator

async function connectSignalR() {
  disconnectSignalR();
  if (!state.user) return;
  try {
    const negRes = await fetch("/hubs/monitoring/negotiate?negotiateVersion=1", { method: "POST" });
    if (negRes.status === 401) { showLoginGate(); return; }
    if (!negRes.ok) throw new Error(`Negotiate HTTP ${negRes.status}`);
    const neg = await negRes.json();
    const token = encodeURIComponent(neg.connectionToken || neg.connectionId || "");
    const proto = window.location.protocol === "https:" ? "wss:" : "ws:";
    const wsUrl = `${proto}//${window.location.host}/hubs/monitoring?id=${token}`;

    const ws = new WebSocket(wsUrl);
    state.ws = ws;

    ws.onopen = () => {
      ws.send(JSON.stringify({ protocol: "json", version: 1 }) + RS);
      state.wsConnected = true;
      $("wsDot").classList.remove("reconnecting");
      if (state.summary) updateLivePill(state.summary);
    };

    ws.onmessage = (ev) => {
      const frames = String(ev.data).split(RS).filter(Boolean);
      for (const raw of frames) {
        try {
          const msg = JSON.parse(raw);
          if (msg.type === 6) {
            ws.send(JSON.stringify({ type: 6 }) + RS); // Keep-alive ping reply
          } else if (msg.type === 1 && msg.target === "SummaryUpdated" && msg.arguments?.[0]) {
            applySummary(msg.arguments[0]);
          } else if (msg.type === 1 && msg.target === "AlertTriggered" && msg.arguments?.[0]) {
            const a = msg.arguments[0];
            showToast(`[${a.severity}] ${a.title}`, a.severity === "Critical" ? "err" : a.severity === "Info" ? "ok" : "info");
          }
        } catch { /* ignore malformed frame */ }
      }
    };

    ws.onclose = () => {
      state.wsConnected = false;
      $("wsDot").classList.add("reconnecting");
      if (state.user) {
        state.wsReconnectTimer = setTimeout(connectSignalR, 4000);
      }
    };

    ws.onerror = () => { try { ws.close(); } catch { } };
  } catch {
    state.wsConnected = false;
    $("wsDot").classList.add("reconnecting");
    if (state.user) {
      state.wsReconnectTimer = setTimeout(connectSignalR, 5000);
    }
  }
}

function disconnectSignalR() {
  if (state.wsReconnectTimer) { clearTimeout(state.wsReconnectTimer); state.wsReconnectTimer = null; }
  state.wsConnected = false;
  if (state.ws) { try { state.ws.close(); } catch { } state.ws = null; }
}

function updateLivePill(data) {
  const mode = state.wsConnected ? "SignalR Live" : "Auto-Sync";
  $("lastUpdated").textContent = `${mode} • ${fmtTime(data.serverTimeUtc)} (${data.checkIntervalSeconds}s)`;
}

// ==================== NAVIGATION & THEME ====================
function switchTab(tab) {
  if (!TAB_META[tab]) return;
  if (tab === "settings" && !isAdmin()) { showToast("Chỉ tài khoản Admin mới được vào Cài đặt.", "err"); return; }
  state.activeTab = tab;
  document.querySelectorAll(".nav-item[data-tab]").forEach(btn => btn.classList.toggle("active", btn.dataset.tab === tab));
  document.querySelectorAll(".tab-view").forEach(view => view.classList.toggle("active", view.id === `tab-${tab}`));
  $("pageTitle").textContent = TAB_META[tab].title;
  $("pageSubtitle").textContent = TAB_META[tab].sub;
  closeMobileSidebar();

  if (tab === "topology") drawTopology();
  if (tab === "settings") loadSettingsForm();
  if (tab === "alerts" && isAdmin()) loadAuditLogs();
  if (tab === "agents" && state.selectedAgentId) fetchAgentHistory(state.selectedAgentId);
}
window.switchTab = switchTab;

document.querySelectorAll(".nav-item[data-tab]").forEach(btn => btn.addEventListener("click", () => switchTab(btn.dataset.tab)));

function closeMobileSidebar() { $("sidebar").classList.remove("open"); $("sidebarOverlay").classList.add("hidden"); }
$("btnMobileMenu").addEventListener("click", () => { $("sidebar").classList.toggle("open"); $("sidebarOverlay").classList.toggle("hidden"); });
$("sidebarOverlay").addEventListener("click", closeMobileSidebar);

function applyTheme(theme) {
  document.documentElement.setAttribute("data-theme", theme);
  localStorage.setItem("netpulse-theme", theme);
  $("themeLabel").textContent = theme === "dark" ? "Chế độ Sáng (Light)" : "Chế độ Tối (Dark)";
  if (state.summary) {
    drawStatusDonut(state.summary);
    if (state.activeTab === "topology") drawTopology();
  }
}
applyTheme(localStorage.getItem("netpulse-theme") || "dark");
$("btnThemeToggle").addEventListener("click", () => applyTheme((document.documentElement.getAttribute("data-theme") || "dark") === "dark" ? "light" : "dark"));

// ==================== SUMMARY APPLICATION ====================
async function fetchSummary() {
  try {
    const res = await fetch("/api/monitoring/summary");
    if (res.status === 401) { showLoginGate(); return; }
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    await applySummary(await res.json());
  } catch (err) {
    $("lastUpdated").textContent = `Lỗi kết nối (${err.message})`;
  }
}

async function applySummary(data) {
  state.summary = data;
  state.devices = data.devices || [];
  state.alerts = data.recentAlerts || [];
  state.agents = data.remoteAgents || [];

  $("envModeBadge").textContent = data.cloudMode ? "Cloud Mode (Docker)" : "Local LAN NOC";
  $("lanCloudNotice").classList.toggle("hidden", !data.cloudMode);
  $("navDeviceCount").textContent = data.totalDevices;
  $("navAgentCount").textContent = data.onlineAgentsCount ?? 0;
  const alertBadge = $("navAlertCount");
  alertBadge.textContent = data.activeAlertsCount;
  alertBadge.classList.toggle("has-alerts", data.activeAlertsCount > 0);
  updateLivePill(data);

  $("kpiTotal").textContent = data.totalDevices;
  $("kpiOnline").textContent = data.onlineCount;
  $("kpiIssues").textContent = `${data.warningCount} / ${data.offlineCount}`;
  $("kpiLatency").textContent = `${data.averageLatencyMs} ms`;
  $("kpiJitterSub").textContent = `Jitter TB: ${data.averageJitterMs ?? 0} ms`;
  $("kpiSla").textContent = `${data.averageUptimePercent ?? 100}%`;
  $("kpiAgents").textContent = `${data.onlineAgentsCount ?? 0} / ${data.totalAgentsCount ?? 0}`;
  $("kpiAlertsSub").textContent = `${data.activeAlertsCount} cảnh báo chưa xử lý`;

  if (!state.selectedDeviceId && state.devices.length > 0) state.selectedDeviceId = state.devices[0].id;
  if (!state.selectedAgentId && state.agents.length > 0) state.selectedAgentId = state.agents[0].agentId;

  const isLocalHost = window.location.hostname === "localhost" || window.location.hostname === "127.0.0.1";
  if (!isLocalHost) {
    $("agentCmdText").textContent = `dotnet run --project src/NetworkMonitoring.Agent -- --server ${window.location.origin} --name "May-Cua-Toi"`;
  } else {
    const activeNic = (data.interfaces || []).find(n => n.operationalStatus === "Up" && n.ipAddress && n.ipAddress !== "-" && !n.ipAddress.startsWith("127."));
    if (activeNic) $("agentCmdText").textContent = `dotnet run --project src/NetworkMonitoring.Agent -- --server http://${activeNic.ipAddress}:${window.location.port || 5080} --name "May-Khac"`;
  }

  syncGroupFilter();
  syncChartSelect();
  syncAgentHistorySelect();
  renderOverviewDevices();
  renderDevicesTable();
  renderAlerts();
  renderAgents();
  renderInterfaces(data.interfaces || []);
  drawStatusDonut(data);
  if (state.lastLanScan) renderLanScanTable(state.lastLanScan);
  if (state.activeTab === "topology") { drawTopology(); refreshTopoInspector(); }

  if (state.selectedDeviceId) fetchDeviceHistory(state.selectedDeviceId);
  if (state.selectedAgentId && state.agents.length > 0) fetchAgentHistory(state.selectedAgentId);
}

function syncGroupFilter() {
  const sel = $("groupFilter"), prev = sel.value;
  const groups = [...new Set(state.devices.map(d => d.group).filter(Boolean))].sort();
  sel.innerHTML = `<option value="ALL">Tất cả nhóm (${groups.length})</option>` + groups.map(g => `<option value="${escapeHtml(g)}">${escapeHtml(g)}</option>`).join("");
  if (groups.includes(prev)) sel.value = prev;
}

function syncChartSelect() {
  const sel = $("chartDeviceSelect"), prev = sel.value || state.selectedDeviceId;
  sel.innerHTML = state.devices.map(d => `<option value="${d.id}">${escapeHtml(d.name)} (${escapeHtml(d.host)})</option>`).join("");
  if (prev && state.devices.some(d => d.id === prev)) { sel.value = prev; state.selectedDeviceId = prev; }
  else if (state.devices.length > 0) { state.selectedDeviceId = state.devices[0].id; sel.value = state.selectedDeviceId; }
}

function syncAgentHistorySelect() {
  const sel = $("agentHistorySelect");
  if (!state.agents.length) {
    sel.innerHTML = `<option value="">Chưa có Agent</option>`;
    $("agentChartsWrap").classList.add("hidden");
    return;
  }
  const prev = state.selectedAgentId;
  sel.innerHTML = state.agents.map(a => `<option value="${escapeHtml(a.agentId)}">${escapeHtml(a.displayName)} (${escapeHtml(a.ipAddress)})</option>`).join("");
  if (prev && state.agents.some(a => a.agentId === prev)) sel.value = prev;
  else { state.selectedAgentId = state.agents[0].agentId; sel.value = state.selectedAgentId; }
  $("agentChartsWrap").classList.remove("hidden");
}

// ==================== RENDER TABLES & CARDS ====================
function renderOverviewDevices() {
  const tbody = $("overviewDeviceBody");
  if (!state.devices.length) { tbody.innerHTML = `<tr><td colspan="8" class="empty-cell">Chưa có thiết bị nào.</td></tr>`; return; }
  tbody.innerHTML = state.devices.map(d => {
    const st = !d.enabled ? "Paused" : d.status;
    return `
      <tr class="${d.id === state.selectedDeviceId ? "selected-row" : ""} ${!d.enabled ? "paused-row" : ""}" onclick="selectDeviceForChart('${d.id}')">
        <td><span class="badge badge-${st}">${st}</span></td>
        <td><strong>${escapeHtml(d.name)}</strong><div style="font-size:0.72rem;color:var(--faint)">${escapeHtml(d.group)}</div></td>
        <td class="mono">${escapeHtml(d.host)}</td>
        <td><span class="proto-tag">${escapeHtml(d.port ? `${d.protocol}:${d.port}` : d.protocol)}</span></td>
        <td><strong>${d.lastLatencyMs != null ? d.lastLatencyMs + " ms" : "-"}</strong></td>
        <td>${d.lastJitterMs != null ? d.lastJitterMs + " ms" : "-"} / <span style="color:${(d.lastPacketLossPercent || 0) > 0 ? "var(--offline)" : "var(--faint)"}">${d.lastPacketLossPercent ?? 0}%</span></td>
        <td><span class="quality-pill ${qualityClass(d.qualityLabel)}">${escapeHtml(d.qualityLabel || "Chưa đo")}</span></td>
        <td><strong>${d.uptimePercent}%</strong></td>
      </tr>`;
  }).join("");
}

function selectDeviceForChart(id) { state.selectedDeviceId = id; $("chartDeviceSelect").value = id; renderOverviewDevices(); fetchDeviceHistory(id); }
window.selectDeviceForChart = selectDeviceForChart;

function renderDevicesTable() {
  const gVal = $("groupFilter").value, sVal = $("statusFilter").value, kw = $("searchInput").value.trim().toLowerCase();
  const filtered = state.devices.filter(d => {
    if (gVal !== "ALL" && d.group !== gVal) return false;
    if (sVal === "Paused" && d.enabled) return false;
    if (sVal !== "ALL" && sVal !== "Paused" && (!d.enabled || d.status !== sVal)) return false;
    if (kw && !`${d.name} ${d.host} ${d.resolvedIp || ""} ${d.group} ${d.protocol}`.toLowerCase().includes(kw)) return false;
    return true;
  });

  const tbody = $("deviceTableBody");
  if (!filtered.length) { tbody.innerHTML = `<tr><td colspan="9" class="empty-cell">Không có thiết bị phù hợp bộ lọc.</td></tr>`; return; }

  tbody.innerHTML = filtered.map(d => {
    const st = !d.enabled ? "Paused" : d.status;
    const minMax = (d.lastMinLatencyMs != null && d.lastMaxLatencyMs != null && d.protocol === "ICMP")
      ? `<div style="font-size:0.71rem;color:var(--faint)">${d.lastMinLatencyMs}–${d.lastMaxLatencyMs} ms</div>` : "";
    const ipSub = d.resolvedIp && d.resolvedIp !== d.host ? `<div style="font-size:0.72rem;color:var(--faint)">${escapeHtml(d.resolvedIp)}</div>` : "";
    const actions = isAdmin()
      ? `<button class="btn btn-xs btn-secondary" onclick="checkDeviceNow('${d.id}')">Test</button>
         <button class="btn btn-xs btn-secondary" onclick="openEditDevice('${d.id}')">Sửa</button>
         <button class="btn btn-xs ${d.enabled ? "btn-warn" : "btn-accent"}" onclick="toggleDevice('${d.id}')">${d.enabled ? "Dừng" : "Bật"}</button>
         <button class="btn btn-xs btn-danger" onclick="deleteDevice('${d.id}','${escapeJs(d.name)}')">Xóa</button>`
      : `<span style="font-size:0.75rem;color:var(--faint)">Chỉ xem</span>`;

    return `
      <tr class="${!d.enabled ? "paused-row" : ""}">
        <td><span class="badge badge-${st}">${st}</span></td>
        <td><strong>${escapeHtml(d.name)}</strong><div style="font-size:0.73rem;color:var(--muted)">${escapeHtml(d.group)}</div></td>
        <td class="mono">${escapeHtml(d.host)}${ipSub}</td>
        <td><span class="proto-tag">${escapeHtml(d.port ? `${d.protocol}:${d.port}` : d.protocol)}</span></td>
        <td><strong>${d.lastLatencyMs != null ? d.lastLatencyMs + " ms" : "-"}</strong>${minMax}</td>
        <td><div>J: <strong>${d.lastJitterMs ?? "-"} ms</strong></div><div style="font-size:0.72rem;color:${(d.lastPacketLossPercent || 0) > 0 ? "var(--offline)" : "var(--faint)"}">Loss: ${d.lastPacketLossPercent ?? 0}%</div></td>
        <td><span class="quality-pill ${qualityClass(d.qualityLabel)}">${escapeHtml(d.qualityLabel || "Chưa đo")}</span></td>
        <td><strong>${d.uptimePercent}%</strong></td>
        <td style="white-space:nowrap;">${actions}</td>
      </tr>`;
  }).join("");
}

function renderAlerts() {
  const renderItems = (list) => {
    if (!list.length) return `<div class="empty-cell">Hệ thống ổn định — chưa có cảnh báo phù hợp.</div>`;
    return list.map(a => `
      <div class="alert-item ${a.severity} ${a.acknowledged ? "acked" : ""}">
        <div class="alert-top">
          <span class="alert-title">[${a.severity}] ${escapeHtml(a.title)}</span>
          ${a.acknowledged
            ? `<span style="font-size:0.72rem;color:var(--faint)">Đã xác nhận</span>`
            : isAdmin() ? `<button class="btn btn-xs btn-secondary" onclick="ackAlert('${a.id}')">ACK</button>` : `<span style="font-size:0.72rem;color:var(--warning)">Chưa ACK</span>`}
        </div>
        <div class="alert-msg">${escapeHtml(a.message)}</div>
        <div class="alert-meta"><span>${escapeHtml(a.host)}</span><span>${fmtDateTime(a.createdAtUtc)}</span></div>
      </div>`).join("");
  };
  $("overviewAlertsList").innerHTML = renderItems(state.alerts.slice(0, 8));
  const sev = $("alertSeverityFilter").value;
  $("alertsListFull").innerHTML = renderItems(sev === "ALL" ? state.alerts : state.alerts.filter(a => a.severity === sev));
}

function renderAgents() {
  const grid = $("agentsGrid");
  if (!state.agents.length) {
    grid.innerHTML = `<div class="empty-cell">Chưa có Remote Agent nào kết nối. Copy lệnh phía trên và chạy trên PC/Server Windows hoặc Linux để xem CPU, RAM và băng thông trực tiếp!</div>`;
    return;
  }
  grid.innerHTML = state.agents.map(a => `
    <div class="agent-card ${a.isOnline ? "" : "offline"} ${a.agentId === state.selectedAgentId ? "selected-agent" : ""}" onclick="selectAgentForCharts('${escapeJs(a.agentId)}')">
      <div class="agent-head">
        <div>
          <div class="agent-name">${escapeHtml(a.displayName)}</div>
          <div class="agent-sub mono">${escapeHtml(a.ipAddress)} • ${escapeHtml(a.hostname)}</div>
          <div class="agent-sub">${escapeHtml(a.osDescription)} • Uptime: ${fmtUptime(a.uptimeSeconds)}</div>
        </div>
        <div style="display:flex;align-items:center;gap:6px;">
          <span class="badge badge-${a.isOnline ? "Online" : "Offline"}">${a.isOnline ? "Online" : "Offline"}</span>
          ${isAdmin() ? `<button class="btn btn-xs btn-danger" onclick="event.stopPropagation(); removeAgent('${escapeJs(a.agentId)}')">Xóa</button>` : ""}
        </div>
      </div>
      <div class="meter-row">
        <div class="meter-label"><span>CPU Usage</span><strong>${a.cpuUsagePercent}%</strong></div>
        <div class="meter-track"><div class="meter-fill ${meterClass(a.cpuUsagePercent)}" style="width:${Math.min(100, a.cpuUsagePercent)}%"></div></div>
      </div>
      <div class="meter-row">
        <div class="meter-label"><span>RAM (${a.memoryUsedMb} / ${a.memoryTotalMb} MB)</span><strong>${a.memoryUsagePercent}%</strong></div>
        <div class="meter-track"><div class="meter-fill ${meterClass(a.memoryUsagePercent)}" style="width:${Math.min(100, a.memoryUsagePercent)}%"></div></div>
      </div>
      <div class="nic-stats">
        <div class="nic-stat-box"><span>RX (Tải xuống)</span><strong>${a.totalRxKBps} KB/s</strong></div>
        <div class="nic-stat-box"><span>TX (Tải lên)</span><strong>${a.totalTxKBps} KB/s</strong></div>
      </div>
      <div class="agent-sub" style="text-align:right;">Heartbeat cuối: ${fmtTime(a.lastSeenUtc)}</div>
    </div>`).join("");
}

function selectAgentForCharts(agentId) {
  state.selectedAgentId = agentId;
  $("agentHistorySelect").value = agentId;
  renderAgents();
  fetchAgentHistory(agentId);
}
window.selectAgentForCharts = selectAgentForCharts;
$("agentHistorySelect").addEventListener("change", () => selectAgentForCharts($("agentHistorySelect").value));

async function fetchAgentHistory(agentId) {
  if (!agentId) return;
  try {
    const res = await fetch(`/api/agents/${encodeURIComponent(agentId)}/history?limit=45`);
    if (!res.ok) return;
    const samples = await res.json();
    drawDualLineChart("agentCpuRamChart", samples, [
      { key: "cpuUsagePercent", color: "#38bdf8", label: "CPU" },
      { key: "memoryUsagePercent", color: "#a855f7", label: "RAM" }
    ], 100, "%");
    const maxNet = Math.max(20, ...samples.flatMap(s => [s.totalRxKBps || 0, s.totalTxKBps || 0])) * 1.15;
    drawDualLineChart("agentNetChart", samples, [
      { key: "totalRxKBps", color: "#10b981", label: "RX" },
      { key: "totalTxKBps", color: "#f59e0b", label: "TX" }
    ], maxNet, " KB/s");
  } catch { /* ignore */ }
}

function drawDualLineChart(canvasId, points, series, fixedMax, unit) {
  const canvas = $(canvasId);
  if (!canvas) return;
  const ctx = canvas.getContext("2d");
  const w = canvas.width, h = canvas.height;
  ctx.clearRect(0, 0, w, h);

  const isLight = document.documentElement.getAttribute("data-theme") === "light";
  const gridColor = isLight ? "rgba(148,163,184,0.35)" : "rgba(51,65,85,0.45)";
  const textColor = isLight ? "#475569" : "#94a3b8";
  const pad = { top: 14, right: 16, bottom: 24, left: 54 };
  const plotW = w - pad.left - pad.right, plotH = h - pad.top - pad.bottom;

  if (!points.length) {
    ctx.fillStyle = textColor; ctx.font = "13px Segoe UI";
    ctx.fillText("Chờ dữ liệu heartbeat từ Agent...", pad.left + 12, h / 2);
    return;
  }

  ctx.strokeStyle = gridColor; ctx.lineWidth = 1; ctx.fillStyle = textColor; ctx.font = "10.5px Segoe UI";
  for (let i = 0; i <= 4; i++) {
    const y = pad.top + (plotH * i) / 4;
    const val = Math.round(fixedMax * (1 - i / 4));
    ctx.beginPath(); ctx.moveTo(pad.left, y); ctx.lineTo(w - pad.right, y); ctx.stroke();
    ctx.fillText(`${val}${unit}`, 4, y + 4);
  }

  const stepX = points.length > 1 ? plotW / (points.length - 1) : plotW;
  series.forEach(s => {
    ctx.beginPath();
    points.forEach((p, idx) => {
      const x = pad.left + idx * stepX;
      const y = pad.top + plotH * (1 - Math.min(p[s.key] || 0, fixedMax) / fixedMax);
      if (idx === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
    });
    ctx.strokeStyle = s.color; ctx.lineWidth = 2.2; ctx.stroke();
  });

  ctx.fillStyle = textColor;
  ctx.fillText(fmtTime(points[0].timestampUtc), pad.left, h - 6);
  ctx.fillText(fmtTime(points[points.length - 1].timestampUtc), w - pad.right - 52, h - 6);
}

function renderInterfaces(interfaces) {
  const grid = $("nicGrid");
  if (!interfaces.length) { grid.innerHTML = `<div class="empty-cell">Không đọc được thông số card mạng cục bộ.</div>`; return; }
  grid.innerHTML = interfaces.slice(0, 6).map(n => `
    <div class="nic-card">
      <div class="nic-head"><span class="nic-name">${escapeHtml(n.name)}</span><span class="badge badge-${n.operationalStatus === "Up" ? "Online" : "Offline"}">${escapeHtml(n.operationalStatus)}</span></div>
      <div class="nic-desc">${escapeHtml(n.description)}</div>
      <div class="nic-desc">IPv4: <strong>${escapeHtml(n.ipAddress)}</strong> | Link: ${n.linkSpeedMbps} Mbps</div>
      <div class="nic-stats">
        <div class="nic-stat-box"><span>RX (Tải xuống)</span><strong>${n.rxKBps} KB/s</strong><span>Tổng: ${fmtBytes(n.totalBytesReceived)}</span></div>
        <div class="nic-stat-box"><span>TX (Tải lên)</span><strong>${n.txKBps} KB/s</strong><span>Tổng: ${fmtBytes(n.totalBytesSent)}</span></div>
      </div>
    </div>`).join("");
}

// ==================== CHARTS (LATENCY + DONUT) ====================
async function fetchDeviceHistory(deviceId) {
  try {
    const res = await fetch(`/api/devices/${encodeURIComponent(deviceId)}/history?limit=45`);
    if (!res.ok) return;
    const history = await res.json();
    const dev = state.devices.find(d => d.id === deviceId);
    $("chartSubtitle").textContent = dev
      ? `${dev.name} (${dev.host}) — Ngưỡng: ${dev.latencyWarningMs} ms | Jitter: ${dev.lastJitterMs ?? 0} ms | ${history.length} mẫu`
      : `Lịch sử đo (${history.length} mẫu)`;
    drawLatencyChart(history, dev ? dev.latencyWarningMs : 150);
  } catch { /* ignore */ }
}

function drawLatencyChart(points, warningThreshold) {
  const canvas = $("latencyChart"), ctx = canvas.getContext("2d");
  const w = canvas.width, h = canvas.height;
  ctx.clearRect(0, 0, w, h);

  const isLight = document.documentElement.getAttribute("data-theme") === "light";
  const gridColor = isLight ? "rgba(148,163,184,0.35)" : "rgba(51,65,85,0.45)";
  const textColor = isLight ? "#475569" : "#94a3b8";
  const pad = { top: 20, right: 20, bottom: 28, left: 50 };
  const plotW = w - pad.left - pad.right, plotH = h - pad.top - pad.bottom;

  if (!points.length) {
    ctx.fillStyle = textColor; ctx.font = "14px Segoe UI";
    ctx.fillText("Chưa có dữ liệu lịch sử đo cho thiết bị này...", pad.left + 20, h / 2);
    return;
  }

  const maxVal = Math.max(20, warningThreshold * 1.15, ...points.map(p => p.latencyMs || 0)) * 1.12;
  ctx.strokeStyle = gridColor; ctx.lineWidth = 1; ctx.fillStyle = textColor; ctx.font = "11px Segoe UI";
  for (let i = 0; i <= 4; i++) {
    const y = pad.top + (plotH * i) / 4;
    ctx.beginPath(); ctx.moveTo(pad.left, y); ctx.lineTo(w - pad.right, y); ctx.stroke();
    ctx.fillText(`${Math.round(maxVal * (1 - i / 4))}ms`, 4, y + 4);
  }

  const warnY = pad.top + plotH * (1 - Math.min(warningThreshold, maxVal) / maxVal);
  ctx.save(); ctx.setLineDash([6, 5]); ctx.strokeStyle = "rgba(245, 158, 11, 0.78)"; ctx.lineWidth = 1.4;
  ctx.beginPath(); ctx.moveTo(pad.left, warnY); ctx.lineTo(w - pad.right, warnY); ctx.stroke(); ctx.restore();

  const stepX = points.length > 1 ? plotW / (points.length - 1) : plotW;
  const coords = points.map((p, idx) => ({
    x: pad.left + idx * stepX,
    y: pad.top + plotH * (1 - Math.min(p.latencyMs || 0, maxVal) / maxVal),
    status: p.status
  }));

  const grad = ctx.createLinearGradient(0, pad.top, 0, pad.top + plotH);
  grad.addColorStop(0, "rgba(56, 189, 248, 0.34)"); grad.addColorStop(1, "rgba(56, 189, 248, 0.01)");
  ctx.beginPath(); ctx.moveTo(coords[0].x, pad.top + plotH);
  coords.forEach(c => ctx.lineTo(c.x, c.y));
  ctx.lineTo(coords[coords.length - 1].x, pad.top + plotH); ctx.closePath();
  ctx.fillStyle = grad; ctx.fill();

  ctx.beginPath(); coords.forEach((c, i) => i === 0 ? ctx.moveTo(c.x, c.y) : ctx.lineTo(c.x, c.y));
  ctx.strokeStyle = "#38bdf8"; ctx.lineWidth = 2.4; ctx.stroke();

  coords.forEach(c => {
    ctx.beginPath(); ctx.arc(c.x, c.y, 3.4, 0, Math.PI * 2);
    ctx.fillStyle = c.status === "Offline" ? "#ef4444" : c.status === "Warning" ? "#f59e0b" : "#10b981";
    ctx.fill();
  });

  ctx.fillStyle = textColor;
  ctx.fillText(fmtTime(points[0].timestampUtc), pad.left, h - 7);
  ctx.fillText(fmtTime(points[points.length - 1].timestampUtc), w - pad.right - 54, h - 7);
}

function drawStatusDonut(data) {
  const canvas = $("statusDonut"), ctx = canvas.getContext("2d");
  const w = canvas.width, h = canvas.height, cx = w / 2, cy = h / 2, r = 82, thickness = 22;
  ctx.clearRect(0, 0, w, h);

  const paused = (data.devices || []).filter(d => !d.enabled).length;
  const slices = [
    { label: "Online", val: data.onlineCount, color: "#10b981", cls: "dot-online" },
    { label: "Warning", val: data.warningCount, color: "#f59e0b", cls: "dot-warning" },
    { label: "Offline", val: data.offlineCount, color: "#ef4444", cls: "dot-offline" },
    { label: "Tạm dừng", val: paused, color: "#64748b", cls: "dot-paused" }
  ];
  const total = slices.reduce((s, i) => s + i.val, 0);
  if (total === 0) {
    ctx.beginPath(); ctx.arc(cx, cy, r, 0, Math.PI * 2); ctx.strokeStyle = "#334155"; ctx.lineWidth = thickness; ctx.stroke();
  } else {
    let start = -Math.PI / 2;
    slices.forEach(s => {
      if (s.val <= 0) return;
      const angle = (s.val / total) * Math.PI * 2;
      ctx.beginPath(); ctx.arc(cx, cy, r, start, start + angle);
      ctx.strokeStyle = s.color; ctx.lineWidth = thickness; ctx.stroke();
      start += angle;
    });
  }

  const isLight = document.documentElement.getAttribute("data-theme") === "light";
  ctx.fillStyle = isLight ? "#0f172a" : "#f1f5f9"; ctx.font = "bold 24px Segoe UI"; ctx.textAlign = "center";
  ctx.fillText(`${data.averageUptimePercent ?? 100}%`, cx, cy + 4);
  ctx.fillStyle = "#94a3b8"; ctx.font = "11px Segoe UI"; ctx.fillText("SLA UPTIME", cx, cy + 22);
  $("donutLegend").innerHTML = slices.map(s => `<div class="legend-item"><span class="legend-left"><i class="dot ${s.cls}"></i>${s.label}</span><strong>${s.val}</strong></div>`).join("");
}

// ==================== TOPOLOGY MAP ====================
function drawTopology() {
  const canvas = $("topologyCanvas"); if (!canvas) return;
  const ctx = canvas.getContext("2d"), w = canvas.width, h = canvas.height, cx = w / 2, cy = h / 2;
  ctx.clearRect(0, 0, w, h);
  const isLight = document.documentElement.getAttribute("data-theme") === "light";

  ctx.strokeStyle = isLight ? "rgba(148,163,184,0.28)" : "rgba(56,189,248,0.1)"; ctx.lineWidth = 1;
  [120, 210].forEach(rad => { ctx.beginPath(); ctx.arc(cx, cy, rad, 0, Math.PI * 2); ctx.stroke(); });

  const items = [...state.devices.map(d => ({ kind: "device", id: d.id, data: d })), ...state.agents.map(a => ({ kind: "agent", id: a.agentId, data: a }))];
  const rx = Math.min(w * 0.37, 340), ry = Math.min(h * 0.37, 195);
  state.topoNodes = items.map((it, i) => {
    const a = (i / Math.max(1, items.length)) * Math.PI * 2 - Math.PI / 2;
    return { ...it, x: cx + Math.cos(a) * rx, y: cy + Math.sin(a) * ry, r: 24 };
  });

  state.topoNodes.forEach((n, idx) => {
    const color = n.kind === "agent" ? (n.data.isOnline ? "#14b8a6" : "#ef4444")
      : !n.data.enabled ? "#64748b" : n.data.status === "Online" ? "#10b981" : n.data.status === "Warning" ? "#f59e0b" : "#ef4444";
    ctx.save(); ctx.strokeStyle = color; ctx.globalAlpha = 0.65;
    ctx.lineWidth = state.selectedTopoNode?.id === n.id ? 3.2 : 1.8;
    if (n.kind === "device" && (n.data.status === "Warning" || !n.data.enabled)) ctx.setLineDash([6, 4]);
    ctx.beginPath(); ctx.moveTo(cx, cy); ctx.lineTo(n.x, n.y); ctx.stroke(); ctx.restore();

    const active = n.kind === "agent" ? n.data.isOnline : (n.data.enabled && n.data.status !== "Offline");
    if (active) {
      const t = (state.topoPulsePhase + idx * 0.17) % 1;
      ctx.beginPath(); ctx.arc(cx + (n.x - cx) * t, cy + (n.y - cy) * t, 3.5, 0, Math.PI * 2);
      ctx.fillStyle = color; ctx.fill();
    }

    const edgeLabel = n.kind === "agent" ? `CPU ${n.data.cpuUsagePercent}%` : n.data.lastLatencyMs != null ? `${n.data.lastLatencyMs} ms` : (n.data.enabled ? n.data.status : "Paused");
    const mx = cx + (n.x - cx) * 0.54, my = cy + (n.y - cy) * 0.54;
    ctx.font = "bold 10.5px Segoe UI"; const tw = ctx.measureText(edgeLabel).width;
    ctx.fillStyle = isLight ? "rgba(255,255,255,0.9)" : "rgba(15,23,42,0.88)"; ctx.fillRect(mx - tw / 2 - 4, my - 8, tw + 8, 16);
    ctx.fillStyle = color; ctx.textAlign = "center"; ctx.fillText(edgeLabel, mx, my + 4);
  });

  ctx.beginPath(); ctx.arc(cx, cy, 42, 0, Math.PI * 2); ctx.fillStyle = "rgba(56, 189, 248, 0.16)"; ctx.fill();
  ctx.beginPath(); ctx.arc(cx, cy, 32, 0, Math.PI * 2); ctx.fillStyle = "#0284c7"; ctx.fill();
  ctx.strokeStyle = "#7dd3fc"; ctx.lineWidth = 2.5; ctx.stroke();
  ctx.fillStyle = "#ffffff"; ctx.font = "bold 12px Segoe UI"; ctx.textAlign = "center"; ctx.fillText("NetPulse", cx, cy - 2);
  ctx.font = "10px Segoe UI"; ctx.fillText("CORE v4", cx, cy + 12);

  state.topoNodes.forEach(n => {
    const color = n.kind === "agent" ? (n.data.isOnline ? "#14b8a6" : "#ef4444")
      : !n.data.enabled ? "#64748b" : n.data.status === "Online" ? "#10b981" : n.data.status === "Warning" ? "#f59e0b" : "#ef4444";
    const sel = state.selectedTopoNode?.id === n.id;
    ctx.beginPath(); ctx.arc(n.x, n.y, n.r + (sel ? 8 : 5), 0, Math.PI * 2);
    ctx.fillStyle = sel ? "rgba(56,189,248,0.28)" : "rgba(148,163,184,0.1)"; ctx.fill();
    ctx.beginPath(); ctx.arc(n.x, n.y, n.r, 0, Math.PI * 2);
    ctx.fillStyle = isLight ? "#ffffff" : "#0f172a"; ctx.fill();
    ctx.strokeStyle = color; ctx.lineWidth = sel ? 3.5 : 2.5; ctx.stroke();
    ctx.fillStyle = color; ctx.font = "bold 10px Segoe UI"; ctx.textAlign = "center";
    ctx.fillText(n.kind === "agent" ? "AGENT" : n.data.protocol, n.x, n.y + 4);
    ctx.fillStyle = isLight ? "#0f172a" : "#e2e8f0"; ctx.font = "bold 11.5px Segoe UI";
    ctx.fillText((n.kind === "agent" ? n.data.displayName : n.data.name).slice(0, 22), n.x, n.y + n.r + 16);
  });
}

$("topologyCanvas").addEventListener("click", (e) => {
  const c = $("topologyCanvas"), r = c.getBoundingClientRect();
  const mx = (e.clientX - r.left) * (c.width / r.width), my = (e.clientY - r.top) * (c.height / r.height);
  const hit = state.topoNodes.find(n => Math.hypot(mx - n.x, my - n.y) <= n.r + 10);
  if (hit) { state.selectedTopoNode = { kind: hit.kind, id: hit.id }; drawTopology(); refreshTopoInspector(); }
});

function refreshTopoInspector() {
  const box = $("topoInspectorBody"); if (!state.selectedTopoNode) return;
  if (state.selectedTopoNode.kind === "device") {
    const d = state.devices.find(x => x.id === state.selectedTopoNode.id); if (!d) return;
    box.innerHTML = `
      <div class="insp-card">
        <div style="display:flex;justify-content:space-between;align-items:center;"><strong>${escapeHtml(d.name)}</strong><span class="badge badge-${d.enabled ? d.status : "Paused"}">${d.enabled ? d.status : "Paused"}</span></div>
        <div class="insp-row"><span>Host / IP</span><strong class="mono">${escapeHtml(d.host)}</strong></div>
        <div class="insp-row"><span>IP phân giải</span><strong class="mono">${escapeHtml(d.resolvedIp || "-")}</strong></div>
        <div class="insp-row"><span>Giao thức</span><strong>${d.protocol}${d.port ? ":" + d.port : ""}</strong></div>
        <div class="insp-row"><span>Độ trễ TB</span><strong>${d.lastLatencyMs ?? "-"} ms</strong></div>
        <div class="insp-row"><span>Jitter / Loss</span><strong>${d.lastJitterMs ?? "-"} ms / ${d.lastPacketLossPercent ?? 0}%</strong></div>
        <div class="insp-row"><span>Uptime SLA</span><strong>${d.uptimePercent}%</strong></div>
        <div style="font-size:0.76rem;color:var(--muted)">${escapeHtml(d.lastMessage || "")}</div>
        ${isAdmin() ? `<div style="display:flex;gap:8px;margin-top:4px;"><button class="btn btn-xs btn-primary" onclick="checkDeviceNow('${d.id}')">Test ngay</button><button class="btn btn-xs btn-secondary" onclick="openEditDevice('${d.id}')">Chỉnh sửa</button></div>` : ""}
      </div>`;
  } else {
    const a = state.agents.find(x => x.agentId === state.selectedTopoNode.id); if (!a) return;
    box.innerHTML = `
      <div class="insp-card">
        <div style="display:flex;justify-content:space-between;align-items:center;"><strong>${escapeHtml(a.displayName)}</strong><span class="badge badge-${a.isOnline ? "Online" : "Offline"}">${a.isOnline ? "Online" : "Offline"}</span></div>
        <div class="insp-row"><span>IP / Host</span><strong class="mono">${escapeHtml(a.ipAddress)}</strong></div>
        <div class="insp-row"><span>CPU / RAM</span><strong>${a.cpuUsagePercent}% / ${a.memoryUsagePercent}%</strong></div>
        <div class="insp-row"><span>RX / TX</span><strong>${a.totalRxKBps} / ${a.totalTxKBps} KB/s</strong></div>
        <div class="insp-row"><span>Uptime</span><strong>${fmtUptime(a.uptimeSeconds)}</strong></div>
      </div>`;
  }
}

setInterval(() => {
  if (state.activeTab === "topology" && state.topoNodes.length > 0) {
    state.topoPulsePhase = (state.topoPulsePhase + 0.025) % 1;
    drawTopology();
  }
}, 80);

// ==================== LAN SCANNER ====================
function renderLanScanTable(scan) {
  if (!scan || !scan.devices) return;
  const monitoredSet = new Set(state.devices.flatMap(d => [d.host, d.resolvedIp || ""]));
  $("lanScanMeta").textContent = `Dải mạng: ${scan.subnetPrefix} | Máy này: ${scan.localIp} | Gateway: ${scan.gatewayIp || "-"} | Tìm thấy ${scan.onlineHostsCount} thiết bị sau ${scan.durationSeconds}s`;
  const tbody = $("lanTableBody");
  if (!scan.devices.length) { tbody.innerHTML = `<tr><td colspan="8" class="empty-cell">Không tìm thấy thiết bị phản hồi trong dải ${escapeHtml(scan.subnetPrefix)}.</td></tr>`; return; }

  tbody.innerHTML = scan.devices.map(d => {
    const isMon = monitoredSet.has(d.ipAddress);
    const roles = `${d.isGateway ? '<span class="role-tag">Router</span>' : ''}${d.isLocalHost ? '<span class="role-tag">Máy này</span>' : ''}`;
    const name = d.isGateway ? "Router Gateway" : d.hostname !== "-" ? d.hostname : `LAN ${d.ipAddress}`;
    return `
      <tr>
        <td class="mono"><strong>${escapeHtml(d.ipAddress)}</strong>${roles}</td>
        <td class="mono">${escapeHtml(d.macAddress)}</td>
        <td>${escapeHtml(d.hostname)}</td>
        <td><strong>${d.latencyMs > 0 ? d.latencyMs + " ms" : "ARP"}</strong></td>
        <td>${d.jitterMs} ms</td>
        <td>${d.packetLossPercent}%</td>
        <td><span class="quality-pill ${qualityClass(d.qualityLabel)}">${escapeHtml(d.qualityLabel)}</span></td>
        <td>${isMon ? `<span class="badge badge-Online">Đã giám sát</span>`
          : isAdmin() ? `<button class="btn btn-xs btn-primary" onclick="addDiscoveredDevice('${escapeJs(d.ipAddress)}','${escapeJs(name)}')">+ Giám sát</button>`
          : `<span style="font-size:0.75rem;color:var(--faint)">Cần Admin</span>`}</td>
      </tr>`;
  }).join("");
}

$("btnLanScan").addEventListener("click", async () => {
  const subnet = $("lanSubnetInput").value.trim();
  $("btnLanScan").disabled = true; $("btnLanScan").textContent = "Đang quét 254 IP...";
  $("lanTableBody").innerHTML = `<tr><td colspan="8" class="empty-cell">Đang quét song song dải mạng LAN và đọc bảng ARP, vui lòng chờ 2–5 giây...</td></tr>`;
  try {
    const res = await fetch(subnet ? `/api/monitoring/lan-scan?subnet=${encodeURIComponent(subnet)}` : "/api/monitoring/lan-scan", { method: "POST" });
    if (!res.ok) throw new Error((await res.json().catch(() => ({}))).message || `HTTP ${res.status}`);
    const data = await res.json();
    state.lastLanScan = data; renderLanScanTable(data);
    showToast(`Quét LAN hoàn tất: tìm thấy ${data.onlineHostsCount} thiết bị!`, "ok");
  } catch (err) {
    $("lanTableBody").innerHTML = `<tr><td colspan="8" class="empty-cell">Lỗi quét LAN: ${escapeHtml(err.message)}</td></tr>`;
    showToast(err.message, "err");
  } finally { $("btnLanScan").disabled = false; $("btnLanScan").textContent = "Quét toàn bộ mạng LAN"; }
});

async function addDiscoveredDevice(ip, name) {
  const res = await fetch("/api/devices", {
    method: "POST", headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ name, host: ip, group: "LAN Discovered", protocol: "ICMP", latencyWarningMs: 60, timeoutMs: 2000, pingCount: 4, enabled: true })
  });
  if (res.ok) { showToast(`Đã thêm ${name} (${ip}) vào giám sát!`, "ok"); await fetchSummary(); }
}
window.addDiscoveredDevice = addDiscoveredDevice;

// ==================== DIAGNOSTIC TOOLS (5-IN-1) ====================
$("probeProtocol").addEventListener("change", () => { $("probePort").style.display = $("probeProtocol").value === "TCP" ? "inline-block" : "none"; });

$("quickProbeForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const host = $("probeHost").value.trim(), protocol = $("probeProtocol").value, port = $("probePort").value ? parseInt($("probePort").value, 10) : null;
  $("probeResult").innerHTML = `<div class="empty-cell">Đang thăm dò ${protocol} tới ${escapeHtml(host)}...</div>`;
  try {
    const res = await fetch("/api/monitoring/probe", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ host, protocol, port, timeoutMs: 3500, pingCount: 4 }) });
    const d = await res.json();
    $("probeResult").innerHTML = `
      <div class="kv-grid">
        <div class="kv-item"><span>Trạng thái</span><span class="badge badge-${d.status}">${d.status}</span></div>
        <div class="kv-item"><span>Độ mượt</span><span class="quality-pill ${qualityClass(d.qualityLabel)}">${escapeHtml(d.qualityLabel)}</span></div>
        <div class="kv-item"><span>IP phân giải</span><strong class="mono">${escapeHtml(d.resolvedIp || "-")}</strong></div>
        <div class="kv-item"><span>Avg / Min / Max</span><strong>${d.latencyMs ?? "-"} / ${d.minLatencyMs ?? "-"} / ${d.maxLatencyMs ?? "-"} ms</strong></div>
        <div class="kv-item"><span>Jitter / Loss</span><strong>${d.jitterMs ?? "-"} ms • ${d.packetLossPercent}%</strong></div>
        <div class="kv-item"><span>Gói nhận / gửi</span><strong>${d.packetsReceived} / ${d.packetsSent}</strong></div>
      </div>
      <div style="margin-top:10px;color:var(--muted);font-size:0.8rem;">${escapeHtml(d.message)}</div>`;
  } catch (err) { $("probeResult").textContent = `Lỗi: ${err.message}`; }
});

$("dnsSslForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const host = $("dnsSslHost").value.trim(), port = parseInt($("dnsSslPort").value, 10) || 443;
  $("btnDnsSsl").disabled = true;
  $("dnsSslResult").innerHTML = `<div class="empty-cell">Đang tra cứu DNS &amp; TLS tới ${escapeHtml(host)}:${port}...</div>`;
  try {
    const res = await fetch("/api/monitoring/dns-ssl", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ host, port }) });
    const d = await res.json();
    const ipv4 = (d.iPv4Addresses || d.ipv4Addresses || []).join(", ") || "-";
    const ipv6 = (d.iPv6Addresses || d.ipv6Addresses || []).slice(0, 2).join(", ") || "-";
    $("dnsSslResult").innerHTML = `
      <div class="kv-grid">
        <div class="kv-item"><span>DNS Lookup</span><strong>${d.dnsLookupMs} ms</strong></div>
        <div class="kv-item"><span>IPv4</span><strong class="mono">${escapeHtml(ipv4)}</strong></div>
        <div class="kv-item"><span>Trạng thái SSL</span><span class="quality-pill ${qualityClass(d.sslStatus)}">${escapeHtml(d.sslStatus || "-")}</span></div>
        <div class="kv-item"><span>Hạn chứng chỉ</span><strong>${d.hasSsl ? `${d.sslDaysRemaining} ngày (${fmtDateTime(d.sslNotAfterUtc)})` : (d.sslError || "-")}</strong></div>
        <div class="kv-item"><span>TLS Protocol</span><strong>${escapeHtml(d.sslProtocol || "-")}</strong></div>
        <div class="kv-item"><span>IPv6</span><strong class="mono">${escapeHtml(ipv6)}</strong></div>
      </div>
      ${d.hasSsl ? `<div style="margin-top:10px;font-size:0.76rem;color:var(--muted);"><strong>Issuer:</strong> ${escapeHtml(d.sslIssuer)}<br/><strong>Subject:</strong> ${escapeHtml(d.sslSubject)}</div>` : ""}`;
  } catch (err) { $("dnsSslResult").textContent = `Lỗi: ${err.message}`; }
  finally { $("btnDnsSsl").disabled = false; }
});

$("tracerouteForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const host = $("traceHost").value.trim(), maxHops = parseInt($("traceMaxHops").value, 10) || 15;
  $("btnTrace").disabled = true; $("btnTrace").textContent = "Đang dò...";
  $("traceResult").innerHTML = `<div class="empty-cell">Đang dò từng chặng định tuyến (TTL 1..${maxHops}) tới ${escapeHtml(host)}...</div>`;
  try {
    const res = await fetch("/api/monitoring/traceroute", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ host, maxHops, timeoutMs: 1000 }) });
    const d = await res.json();
    $("traceMeta").textContent = `Đích: ${d.host} (${d.resolvedIp || "-"}) — ${d.hops.length} chặng trong ${d.durationSeconds}s`;
    const noteHtml = d.note ? `<div class="info-banner" style="margin-bottom:8px;">${escapeHtml(d.note)}</div>` : "";
    const rows = (d.hops || []).map(h => `
      <div class="hop-row ${h.status === "Destination" || h.status.includes("Reachable") ? "dest" : ""}">
        <span class="hop-num">#${h.hop}</span>
        <span class="mono">${escapeHtml(h.ipAddress)}</span>
        <span style="color:var(--muted);overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">${escapeHtml(h.hostname)}</span>
        <strong style="text-align:right;">${h.latencyMs != null ? h.latencyMs + " ms" : "*"}</strong>
      </div>`).join("");
    $("traceResult").innerHTML = `${noteHtml}<div class="hop-list">${rows || '<div class="empty-cell">Không có chặng nào phản hồi.</div>'}</div>`;
  } catch (err) { $("traceResult").textContent = `Lỗi Traceroute: ${err.message}`; }
  finally { $("btnTrace").disabled = false; $("btnTrace").textContent = "Dò đường đi"; }
});

$("geoIpForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const host = $("geoIpHost").value.trim();
  $("btnGeoIp").disabled = true;
  $("geoIpResult").innerHTML = `<div class="empty-cell">Đang tra cứu GeoIP &amp; nhà mạng ISP cho ${escapeHtml(host)}...</div>`;
  try {
    const res = await fetch("/api/monitoring/geoip", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ host }) });
    const d = await res.json();
    if (!d.success) {
      $("geoIpResult").innerHTML = `<div class="empty-cell">${escapeHtml(d.error || "Không tra cứu được GeoIP.")}</div>`;
    } else {
      $("geoIpResult").innerHTML = `
        <div class="kv-grid">
          <div class="kv-item"><span>Địa chỉ IP</span><strong class="mono">${escapeHtml(d.ipAddress)}</strong></div>
          <div class="kv-item"><span>Quốc gia</span><strong>${escapeHtml(d.country)} (${escapeHtml(d.countryCode)})</strong></div>
          <div class="kv-item"><span>Thành phố / Vùng</span><strong>${escapeHtml(d.city)}, ${escapeHtml(d.region)}</strong></div>
          <div class="kv-item"><span>Nhà mạng (ISP)</span><strong>${escapeHtml(d.isp)}</strong></div>
          <div class="kv-item"><span>Tổ chức (Org)</span><strong>${escapeHtml(d.org)}</strong></div>
          <div class="kv-item"><span>ASN / Múi giờ</span><strong>${escapeHtml(d.asn)} • ${escapeHtml(d.timezone)}</strong></div>
        </div>
        ${d.latitude != null ? `<div style="margin-top:10px;font-size:0.78rem;color:var(--muted);">Tọa độ GPS ước tính: <strong>${d.latitude}, ${d.longitude}</strong></div>` : ""}`;
    }
  } catch (err) { $("geoIpResult").textContent = `Lỗi GeoIP: ${err.message}`; }
  finally { $("btnGeoIp").disabled = false; }
});

$("portScanForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const host = $("portScanHost").value.trim(), ports = $("portScanPorts").value.trim();
  $("btnPortScan").disabled = true; $("btnPortScan").textContent = "Đang quét...";
  $("portScanGrid").innerHTML = `<div class="empty-cell">Đang quét song song các cổng TCP tới ${escapeHtml(host)}...</div>`;
  try {
    const res = await fetch("/api/monitoring/port-scan", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ host, ports: ports || null, timeoutMs: 1200 }) });
    const d = await res.json();
    $("portScanMeta").textContent = `Đích: ${d.host} (${d.resolvedIp || "-"}) — Mở ${d.openCount}/${d.totalScanned} cổng trong ${d.durationSeconds}s`;
    $("portScanGrid").innerHTML = (d.ports || []).map(p => `
      <div class="port-tile ${p.isOpen ? "open" : ""}">
        <div class="port-tile-top"><span class="port-num">:${p.port}</span><span class="badge badge-${p.isOpen ? "Online" : "Paused"}">${p.isOpen ? "OPEN" : "Closed"}</span></div>
        <div class="port-svc">${escapeHtml(p.serviceName)} ${p.latencyMs != null ? `• ${p.latencyMs} ms` : ""}</div>
      </div>`).join("");
    showToast(`Quét cổng hoàn tất: ${d.openCount} cổng mở!`, "ok");
  } catch (err) { $("portScanGrid").innerHTML = `<div class="empty-cell">Lỗi quét cổng: ${escapeHtml(err.message)}</div>`; }
  finally { $("btnPortScan").disabled = false; $("btnPortScan").textContent = "Quét cổng ngay"; }
});

// ==================== AUDIT LOG ====================
async function loadAuditLogs() {
  if (!isAdmin()) return;
  try {
    const res = await fetch("/api/audit?limit=80");
    if (!res.ok) return;
    const logs = await res.json();
    const tbody = $("auditTableBody");
    if (!logs.length) { tbody.innerHTML = `<tr><td colspan="7" class="empty-cell">Chưa có bản ghi thao tác nào.</td></tr>`; return; }
    tbody.innerHTML = logs.map(l => `
      <tr>
        <td style="white-space:nowrap;">${fmtDateTime(l.timestampUtc)}</td>
        <td><strong>${escapeHtml(l.username)}</strong></td>
        <td><span class="role-chip role-${l.role}">${escapeHtml(l.role)}</span></td>
        <td><span class="proto-tag">${escapeHtml(l.action)}</span></td>
        <td>${escapeHtml(l.target)}</td>
        <td style="color:var(--muted);">${escapeHtml(l.details)}</td>
        <td class="mono">${escapeHtml(l.ipAddress)}</td>
      </tr>`).join("");
  } catch { /* ignore */ }
}
$("btnRefreshAudit").addEventListener("click", loadAuditLogs);

// ==================== CRUD & SETTINGS ACTIONS ====================
const toggleModal = (show) => $("deviceModal").classList.toggle("hidden", !show);

$("btnOpenAdd").addEventListener("click", () => {
  $("deviceForm").reset(); $("devId").value = "";
  $("deviceModalTitle").textContent = "Thêm mục tiêu giám sát mới";
  $("btnSaveDevice").textContent = "Lưu & Kiểm tra ngay";
  toggleModal(true);
});

function openEditDevice(id) {
  const d = state.devices.find(x => x.id === id); if (!d) return;
  $("devId").value = d.id; $("devName").value = d.name; $("devHost").value = d.host;
  $("devGroup").value = d.group; $("devProtocol").value = d.protocol; $("devPort").value = d.port ?? "";
  $("devWarningMs").value = d.latencyWarningMs; $("devPingCount").value = d.pingCount || 4;
  $("deviceModalTitle").textContent = `Chỉnh sửa thiết bị: ${d.name}`;
  $("btnSaveDevice").textContent = "Cập nhật & Kiểm tra";
  toggleModal(true);
}
window.openEditDevice = openEditDevice;

$("btnCloseModal").addEventListener("click", () => toggleModal(false));
$("btnCancelModal").addEventListener("click", () => toggleModal(false));

$("deviceForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const id = $("devId").value.trim(), portVal = $("devPort").value;
  const payload = {
    name: $("devName").value.trim(), host: $("devHost").value.trim(), group: $("devGroup").value.trim() || "General",
    protocol: $("devProtocol").value, port: portVal ? parseInt(portVal, 10) : null,
    latencyWarningMs: parseInt($("devWarningMs").value, 10) || 200, timeoutMs: 3000,
    pingCount: parseInt($("devPingCount").value, 10) || 4, enabled: true
  };
  const res = await fetch(id ? `/api/devices/${encodeURIComponent(id)}` : "/api/devices", {
    method: id ? "PUT" : "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(payload)
  });
  if (!res.ok) { const err = await res.json().catch(() => ({})); showToast(err.message || "Không thể lưu thiết bị.", "err"); return; }
  toggleModal(false); showToast(id ? "Đã cập nhật thiết bị thành công!" : "Đã thêm thiết bị mới!", "ok");
  await fetchSummary();
});

async function checkDeviceNow(id) {
  const res = await fetch(`/api/devices/${encodeURIComponent(id)}/check`, { method: "POST" });
  if (res.ok) showToast("Đã kiểm tra lại thiết bị!", "ok");
}
window.checkDeviceNow = checkDeviceNow;

async function toggleDevice(id) {
  const res = await fetch(`/api/devices/${encodeURIComponent(id)}/toggle`, { method: "POST" });
  if (res.ok) { const d = await res.json(); showToast(d.enabled ? `Đã bật lại ${d.name}` : `Đã tạm dừng ${d.name}`, "info"); }
}
window.toggleDevice = toggleDevice;

async function deleteDevice(id, name) {
  if (!confirm(`Xóa thiết bị "${name}" khỏi danh sách giám sát?`)) return;
  const res = await fetch(`/api/devices/${encodeURIComponent(id)}`, { method: "DELETE" });
  if (res.ok) { if (state.selectedDeviceId === id) state.selectedDeviceId = null; showToast(`Đã xóa thiết bị ${name}`, "info"); }
}
window.deleteDevice = deleteDevice;

async function removeAgent(agentId) {
  if (!confirm(`Xóa Remote Agent "${agentId}" khỏi Dashboard?`)) return;
  const res = await fetch(`/api/agents/${encodeURIComponent(agentId)}`, { method: "DELETE" });
  if (res.ok) { if (state.selectedAgentId === agentId) state.selectedAgentId = null; showToast(`Đã xóa Agent ${agentId}`, "info"); }
}
window.removeAgent = removeAgent;

async function ackAlert(id) { await fetch(`/api/monitoring/alerts/${encodeURIComponent(id)}/ack`, { method: "POST" }); }
window.ackAlert = ackAlert;

async function ackAllAlerts() {
  const res = await fetch("/api/monitoring/alerts/ack-all", { method: "POST" });
  if (res.ok) showToast("Đã xác nhận toàn bộ cảnh báo!", "ok");
}
$("btnAckAll").addEventListener("click", ackAllAlerts);
$("btnAckAllQuick").addEventListener("click", ackAllAlerts);

$("btnSweep").addEventListener("click", async () => {
  $("btnSweep").disabled = true;
  await fetch("/api/monitoring/sweep", { method: "POST" });
  $("btnSweep").disabled = false;
  showToast("Đã quét xong toàn bộ thiết bị!", "ok");
});

$("btnCopyAgentCmd").addEventListener("click", async () => {
  try { await navigator.clipboard.writeText($("agentCmdText").textContent); showToast("Đã copy lệnh chạy Remote Agent!", "ok"); }
  catch { showToast("Hãy bôi đen copy thủ công.", "err"); }
});

// Settings (Webhook + Telegram)
async function loadSettingsForm() {
  if (!isAdmin()) return;
  try {
    const res = await fetch("/api/monitoring/settings"); if (!res.ok) return;
    const s = await res.json();
    $("setInterval").value = s.checkIntervalSeconds; $("setTimeout").value = s.defaultTimeoutMs;
    $("setWebhookEnabled").checked = !!s.webhookEnabled; $("setWebhookUrl").value = s.webhookUrl || "";
    $("setTgEnabled").checked = !!s.telegramEnabled; $("setTgToken").value = s.telegramBotToken || "";
    $("setTgChatId").value = s.telegramChatId || "";
    $("setNotifyWarn").checked = !!s.notifyOnWarning; $("setNotifyRec").checked = !!s.notifyOnRecovery;
  } catch { /* ignore */ }
}

$("settingsForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const payload = {
    checkIntervalSeconds: parseInt($("setInterval").value, 10) || 10,
    defaultTimeoutMs: parseInt($("setTimeout").value, 10) || 3000,
    webhookEnabled: $("setWebhookEnabled").checked, webhookUrl: $("setWebhookUrl").value.trim(),
    telegramEnabled: $("setTgEnabled").checked, telegramBotToken: $("setTgToken").value.trim(),
    telegramChatId: $("setTgChatId").value.trim(),
    notifyOnWarning: $("setNotifyWarn").checked, notifyOnRecovery: $("setNotifyRec").checked
  };
  const res = await fetch("/api/monitoring/settings", { method: "PUT", headers: { "Content-Type": "application/json" }, body: JSON.stringify(payload) });
  showToast(res.ok ? "Đã lưu cấu hình thành công!" : "Lưu cấu hình thất bại.", res.ok ? "ok" : "err");
});

$("btnTestWebhook").addEventListener("click", async () => {
  const res = await fetch("/api/monitoring/settings/test-webhook", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ webhookUrl: $("setWebhookUrl").value.trim() }) });
  const data = await res.json().catch(() => ({ message: "Lỗi gửi Webhook" }));
  showToast(data.message, res.ok ? "ok" : "err");
});

$("btnTestTelegram").addEventListener("click", async () => {
  const res = await fetch("/api/monitoring/settings/test-telegram", {
    method: "POST", headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ telegramBotToken: $("setTgToken").value.trim(), telegramChatId: $("setTgChatId").value.trim() })
  });
  const data = await res.json().catch(() => ({ message: "Lỗi gửi Telegram" }));
  showToast(data.message, res.ok ? "ok" : "err");
});

$("groupFilter").addEventListener("change", renderDevicesTable);
$("statusFilter").addEventListener("change", renderDevicesTable);
$("searchInput").addEventListener("input", renderDevicesTable);
$("alertSeverityFilter").addEventListener("change", renderAlerts);
$("chartDeviceSelect").addEventListener("change", () => selectDeviceForChart($("chartDeviceSelect").value));

// Boot!
checkAuthAndBoot();
