const state = {
  activeTab: "overview",
  summary: null,
  devices: [],
  alerts: [],
  agents: [],
  selectedDeviceId: null,
  selectedTopoNode: null,
  topoNodes: [],
  topoPulsePhase: 0,
  lastLanScan: null,
  pollTimer: null
};

const TAB_META = {
  overview: { title: "Tổng quan Hệ thống Mạng", sub: "Trung tâm Giám sát & Điều hành Mạng Thời gian thực (NOC)" },
  topology: { title: "Bản đồ Sơ đồ Mạng (Topology Map)", sub: "Trực quan hóa kết nối thời gian thực giữa Máy chủ, Thiết bị & Remote Agents" },
  devices:  { title: "Quản lý Thiết bị & Dịch vụ", sub: "Thêm, chỉnh sửa, tạm dừng/tiếp tục, kiểm tra tức thời và xuất báo cáo CSV" },
  lan:      { title: "Quét Mạng LAN Tự Động", sub: "Phát hiện thiết bị chung Wi-Fi/LAN (.1 – .254), đọc MAC ARP, đo Jitter & Loss" },
  agents:   { title: "Máy tính / Server Từ Xa (Remote Agents)", sub: "Thu thập trực tiếp % CPU, RAM và băng thông mạng thực RX/TX" },
  tools:    { title: "Bộ Công cụ Chẩn đoán Mạng", sub: "Quick Probe đa gói, TCP Port Scanner và Kiểm tra DNS & Chứng chỉ SSL/TLS" },
  alerts:   { title: "Nhật ký Cảnh báo & Báo cáo", sub: "Theo dõi sự cố, xác nhận xử lý (ACK) và xuất báo cáo CSV tiếng Việt" },
  settings: { title: "Cài đặt Hệ thống & Webhook", sub: "Cấu hình chu kỳ quét động và kênh gửi cảnh báo Discord / Slack / Webhook" }
};

const $ = (id) => document.getElementById(id);

function showToast(msg, type = "info") {
  const box = $("toastContainer");
  const el = document.createElement("div");
  el.className = `toast ${type}`;
  el.textContent = msg;
  box.appendChild(el);
  setTimeout(() => { el.style.opacity = "0"; setTimeout(() => el.remove(), 220); }, 3200);
}

function fmtTime(iso) {
  if (!iso) return "-";
  return new Date(iso).toLocaleTimeString("vi-VN", { hour12: false });
}

function fmtDateTime(iso) {
  if (!iso) return "-";
  return new Date(iso).toLocaleString("vi-VN", { hour12: false });
}

function fmtBytes(bytes) {
  if (!bytes || bytes < 1024) return `${bytes || 0} B`;
  const units = ["KB", "MB", "GB", "TB"];
  let val = bytes / 1024;
  let idx = 0;
  while (val >= 1024 && idx < units.length - 1) { val /= 1024; idx++; }
  return `${val.toFixed(1)} ${units[idx]}`;
}

function fmtUptime(sec) {
  if (!sec || sec < 60) return `${sec || 0}s`;
  const d = Math.floor(sec / 86400);
  const h = Math.floor((sec % 86400) / 3600);
  const m = Math.floor((sec % 3600) / 60);
  return d > 0 ? `${d}d ${h}h` : h > 0 ? `${h}h ${m}m` : `${m}m`;
}

function qualityClass(label) {
  if (!label) return "q-neutral";
  if (label.includes("Xuất sắc") || label.includes("Hợp lệ")) return "q-excellent";
  if (label.includes("Tốt") || label.includes("ARP")) return "q-good";
  if (label.includes("Trung bình") || label.includes("Sắp hết")) return "q-fair";
  if (label.includes("Kém") || label.includes("Mất") || label.includes("Lỗi") || label.includes("Đã hết")) return "q-poor";
  return "q-neutral";
}

function meterClass(pct) {
  return pct >= 85 ? "crit" : pct >= 65 ? "warn" : "";
}

function escapeHtml(str) {
  return String(str ?? "").replace(/[&<>"']/g, m => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;" })[m]);
}

function escapeJs(str) {
  return String(str ?? "").replace(/\\/g, "\\\\").replace(/'/g, "\\'");
}

// ==================== NAVIGATION & THEME ====================
function switchTab(tab) {
  if (!TAB_META[tab]) return;
  state.activeTab = tab;
  document.querySelectorAll(".nav-item").forEach(btn => btn.classList.toggle("active", btn.dataset.tab === tab));
  document.querySelectorAll(".tab-view").forEach(view => view.classList.toggle("active", view.id === `tab-${tab}`));
  $("pageTitle").textContent = TAB_META[tab].title;
  $("pageSubtitle").textContent = TAB_META[tab].sub;
  closeMobileSidebar();

  if (tab === "topology") drawTopology();
  if (tab === "settings") loadSettingsForm();
}
window.switchTab = switchTab;

document.querySelectorAll(".nav-item").forEach(btn => {
  btn.addEventListener("click", () => switchTab(btn.dataset.tab));
});

function closeMobileSidebar() {
  $("sidebar").classList.remove("open");
  $("sidebarOverlay").classList.add("hidden");
}
$("btnMobileMenu").addEventListener("click", () => {
  $("sidebar").classList.toggle("open");
  $("sidebarOverlay").classList.toggle("hidden");
});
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
$("btnThemeToggle").addEventListener("click", () => {
  const curr = document.documentElement.getAttribute("data-theme") || "dark";
  applyTheme(curr === "dark" ? "light" : "dark");
});

// ==================== DATA FETCHING ====================
async function fetchSummary() {
  try {
    const res = await fetch("/api/monitoring/summary");
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const data = await res.json();

    state.summary = data;
    state.devices = data.devices || [];
    state.alerts = data.recentAlerts || [];
    state.agents = data.remoteAgents || [];

    // Badges & Header
    $("envModeBadge").textContent = data.cloudMode ? "Cloud Mode (Docker)" : "Local LAN NOC";
    $("lanCloudNotice").classList.toggle("hidden", !data.cloudMode);
    $("navDeviceCount").textContent = data.totalDevices;
    $("navAgentCount").textContent = data.onlineAgentsCount ?? 0;
    const alertBadge = $("navAlertCount");
    alertBadge.textContent = data.activeAlertsCount;
    alertBadge.classList.toggle("has-alerts", data.activeAlertsCount > 0);
    $("lastUpdated").textContent = `${fmtTime(data.serverTimeUtc)} • ${data.checkIntervalSeconds}s`;

    // KPI Cards
    $("kpiTotal").textContent = data.totalDevices;
    $("kpiOnline").textContent = data.onlineCount;
    $("kpiIssues").textContent = `${data.warningCount} / ${data.offlineCount}`;
    $("kpiLatency").textContent = `${data.averageLatencyMs} ms`;
    $("kpiJitterSub").textContent = `Jitter TB: ${data.averageJitterMs ?? 0} ms`;
    $("kpiSla").textContent = `${data.averageUptimePercent ?? 100}%`;
    $("kpiAgents").textContent = `${data.onlineAgentsCount ?? 0} / ${data.totalAgentsCount ?? 0}`;
    $("kpiAlertsSub").textContent = `${data.activeAlertsCount} cảnh báo chưa xử lý`;

    if (!state.selectedDeviceId && state.devices.length > 0) {
      state.selectedDeviceId = state.devices[0].id;
    }

    // Suggested Remote Agent Command
    const isLocalHost = window.location.hostname === "localhost" || window.location.hostname === "127.0.0.1";
    if (!isLocalHost) {
      $("agentCmdText").textContent = `dotnet run --project src/NetworkMonitoring.Agent -- --server ${window.location.origin} --name "May-Cua-Toi"`;
    } else {
      const activeNic = (data.interfaces || []).find(n =>
        n.operationalStatus === "Up" && n.ipAddress && n.ipAddress !== "-" && !n.ipAddress.startsWith("127."));
      if (activeNic) {
        $("agentCmdText").textContent = `dotnet run --project src/NetworkMonitoring.Agent -- --server http://${activeNic.ipAddress}:${window.location.port || 5080} --name "May-Khac"`;
      }
    }

    syncGroupFilter();
    syncChartSelect();
    renderOverviewDevices();
    renderDevicesTable();
    renderAlerts();
    renderAgents();
    renderInterfaces(data.interfaces || []);
    drawStatusDonut(data);
    if (state.lastLanScan) renderLanScanTable(state.lastLanScan);
    if (state.activeTab === "topology") {
      drawTopology();
      refreshTopoInspector();
    }

    if (state.selectedDeviceId) {
      await fetchDeviceHistory(state.selectedDeviceId);
    }
  } catch (err) {
    $("lastUpdated").textContent = `Mất kết nối API (${err.message})`;
  }
}

function syncGroupFilter() {
  const select = $("groupFilter");
  const prev = select.value;
  const groups = [...new Set(state.devices.map(d => d.group).filter(Boolean))].sort();
  select.innerHTML = `<option value="ALL">Tất cả nhóm (${groups.length})</option>` +
    groups.map(g => `<option value="${escapeHtml(g)}">${escapeHtml(g)}</option>`).join("");
  if (groups.includes(prev)) select.value = prev;
}

function syncChartSelect() {
  const sel = $("chartDeviceSelect");
  const prev = sel.value || state.selectedDeviceId;
  sel.innerHTML = state.devices
    .map(d => `<option value="${d.id}">${escapeHtml(d.name)} (${escapeHtml(d.host)})</option>`)
    .join("");
  if (prev && state.devices.some(d => d.id === prev)) {
    sel.value = prev;
    state.selectedDeviceId = prev;
  } else if (state.devices.length > 0) {
    state.selectedDeviceId = state.devices[0].id;
    sel.value = state.selectedDeviceId;
  }
}

// ==================== RENDER TABLES & CARDS ====================
function renderOverviewDevices() {
  const tbody = $("overviewDeviceBody");
  if (!state.devices.length) {
    tbody.innerHTML = `<tr><td colspan="8" class="empty-cell">Chưa có thiết bị nào.</td></tr>`;
    return;
  }
  tbody.innerHTML = state.devices.map(d => {
    const selected = d.id === state.selectedDeviceId ? "selected-row" : "";
    const statusText = !d.enabled ? "Paused" : d.status;
    const protoLabel = d.port ? `${d.protocol}:${d.port}` : d.protocol;
    const latency = d.lastLatencyMs != null ? `${d.lastLatencyMs} ms` : "-";
    const jitter = d.lastJitterMs != null ? `${d.lastJitterMs} ms` : "-";
    return `
      <tr class="${selected} ${!d.enabled ? "paused-row" : ""}" onclick="selectDeviceForChart('${d.id}')">
        <td><span class="badge badge-${statusText}">${statusText}</span></td>
        <td><strong>${escapeHtml(d.name)}</strong><div style="font-size:0.72rem;color:var(--faint)">${escapeHtml(d.group)}</div></td>
        <td class="mono">${escapeHtml(d.host)}</td>
        <td><span class="proto-tag">${escapeHtml(protoLabel)}</span></td>
        <td><strong>${latency}</strong></td>
        <td>${jitter} / <span style="color:${(d.lastPacketLossPercent || 0) > 0 ? "var(--offline)" : "var(--faint)"}">${d.lastPacketLossPercent ?? 0}%</span></td>
        <td><span class="quality-pill ${qualityClass(d.qualityLabel)}">${escapeHtml(d.qualityLabel || "Chưa đo")}</span></td>
        <td><strong>${d.uptimePercent}%</strong></td>
      </tr>
    `;
  }).join("");
}

function selectDeviceForChart(id) {
  state.selectedDeviceId = id;
  $("chartDeviceSelect").value = id;
  renderOverviewDevices();
  fetchDeviceHistory(id);
}
window.selectDeviceForChart = selectDeviceForChart;

function renderDevicesTable() {
  const groupVal = $("groupFilter").value;
  const statusVal = $("statusFilter").value;
  const keyword = $("searchInput").value.trim().toLowerCase();

  const filtered = state.devices.filter(d => {
    if (groupVal !== "ALL" && d.group !== groupVal) return false;
    if (statusVal === "Paused" && d.enabled) return false;
    if (statusVal !== "ALL" && statusVal !== "Paused" && (!d.enabled || d.status !== statusVal)) return false;
    if (keyword) {
      const hay = `${d.name} ${d.host} ${d.resolvedIp || ""} ${d.group} ${d.protocol}`.toLowerCase();
      if (!hay.includes(keyword)) return false;
    }
    return true;
  });

  const tbody = $("deviceTableBody");
  if (!filtered.length) {
    tbody.innerHTML = `<tr><td colspan="9" class="empty-cell">Không có thiết bị phù hợp bộ lọc.</td></tr>`;
    return;
  }

  tbody.innerHTML = filtered.map(d => {
    const statusText = !d.enabled ? "Paused" : d.status;
    const protoLabel = d.port ? `${d.protocol}:${d.port}` : d.protocol;
    const latency = d.lastLatencyMs != null ? `${d.lastLatencyMs} ms` : "-";
    const minMax = (d.lastMinLatencyMs != null && d.lastMaxLatencyMs != null && d.protocol === "ICMP")
      ? `<div style="font-size:0.71rem;color:var(--faint)">${d.lastMinLatencyMs}–${d.lastMaxLatencyMs} ms</div>` : "";
    const ipSub = d.resolvedIp && d.resolvedIp !== d.host
      ? `<div style="font-size:0.72rem;color:var(--faint)">${escapeHtml(d.resolvedIp)}</div>` : "";

    return `
      <tr class="${!d.enabled ? "paused-row" : ""}">
        <td><span class="badge badge-${statusText}">${statusText}</span></td>
        <td><strong>${escapeHtml(d.name)}</strong><div style="font-size:0.73rem;color:var(--muted)">${escapeHtml(d.group)}</div></td>
        <td class="mono">${escapeHtml(d.host)}${ipSub}</td>
        <td><span class="proto-tag">${escapeHtml(protoLabel)}</span></td>
        <td><strong>${latency}</strong>${minMax}</td>
        <td><div>J: <strong>${d.lastJitterMs ?? "-"} ms</strong></div><div style="font-size:0.72rem;color:${(d.lastPacketLossPercent || 0) > 0 ? "var(--offline)" : "var(--faint)"}">Loss: ${d.lastPacketLossPercent ?? 0}%</div></td>
        <td><span class="quality-pill ${qualityClass(d.qualityLabel)}">${escapeHtml(d.qualityLabel || "Chưa đo")}</span></td>
        <td><strong>${d.uptimePercent}%</strong></td>
        <td style="white-space:nowrap;">
          <button class="btn btn-xs btn-secondary" onclick="checkDeviceNow('${d.id}')">Test</button>
          <button class="btn btn-xs btn-secondary" onclick="openEditDevice('${d.id}')">Sửa</button>
          <button class="btn btn-xs ${d.enabled ? "btn-warn" : "btn-accent"}" onclick="toggleDevice('${d.id}')">${d.enabled ? "Dừng" : "Bật"}</button>
          <button class="btn btn-xs btn-danger" onclick="deleteDevice('${d.id}', '${escapeJs(d.name)}')">Xóa</button>
        </td>
      </tr>
    `;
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
            : `<button class="btn btn-xs btn-secondary" onclick="ackAlert('${a.id}')">ACK</button>`}
        </div>
        <div class="alert-msg">${escapeHtml(a.message)}</div>
        <div class="alert-meta"><span>${escapeHtml(a.host)}</span><span>${fmtDateTime(a.createdAtUtc)}</span></div>
      </div>
    `).join("");
  };

  $("overviewAlertsList").innerHTML = renderItems(state.alerts.slice(0, 8));

  const sev = $("alertSeverityFilter").value;
  const filtered = sev === "ALL" ? state.alerts : state.alerts.filter(a => a.severity === sev);
  $("alertsListFull").innerHTML = renderItems(filtered);
}

function renderAgents() {
  const grid = $("agentsGrid");
  if (!state.agents.length) {
    grid.innerHTML = `<div class="empty-cell">Chưa có Remote Agent nào kết nối. Copy lệnh phía trên và chạy trên PC/Server Windows hoặc Linux để xem CPU, RAM và băng thông trực tiếp!</div>`;
    return;
  }

  grid.innerHTML = state.agents.map(a => `
    <div class="agent-card ${a.isOnline ? "" : "offline"}">
      <div class="agent-head">
        <div>
          <div class="agent-name">${escapeHtml(a.displayName)}</div>
          <div class="agent-sub mono">${escapeHtml(a.ipAddress)} • ${escapeHtml(a.hostname)}</div>
          <div class="agent-sub">${escapeHtml(a.osDescription)} • Uptime: ${fmtUptime(a.uptimeSeconds)}</div>
        </div>
        <div style="display:flex;align-items:center;gap:6px;">
          <span class="badge badge-${a.isOnline ? "Online" : "Offline"}">${a.isOnline ? "Online" : "Offline"}</span>
          <button class="btn btn-xs btn-danger" onclick="removeAgent('${escapeJs(a.agentId)}')">Xóa</button>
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
    </div>
  `).join("");
}

function renderInterfaces(interfaces) {
  const grid = $("nicGrid");
  if (!interfaces.length) {
    grid.innerHTML = `<div class="empty-cell">Không đọc được thông số card mạng cục bộ.</div>`;
    return;
  }
  grid.innerHTML = interfaces.slice(0, 6).map(n => `
    <div class="nic-card">
      <div class="nic-head">
        <span class="nic-name">${escapeHtml(n.name)}</span>
        <span class="badge badge-${n.operationalStatus === "Up" ? "Online" : "Offline"}">${escapeHtml(n.operationalStatus)}</span>
      </div>
      <div class="nic-desc">${escapeHtml(n.description)}</div>
      <div class="nic-desc">IPv4: <strong>${escapeHtml(n.ipAddress)}</strong> | Link: ${n.linkSpeedMbps} Mbps</div>
      <div class="nic-stats">
        <div class="nic-stat-box"><span>RX (Tải xuống)</span><strong>${n.rxKBps} KB/s</strong><span>Tổng: ${fmtBytes(n.totalBytesReceived)}</span></div>
        <div class="nic-stat-box"><span>TX (Tải lên)</span><strong>${n.txKBps} KB/s</strong><span>Tổng: ${fmtBytes(n.totalBytesSent)}</span></div>
      </div>
    </div>
  `).join("");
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
  const canvas = $("latencyChart");
  const ctx = canvas.getContext("2d");
  const w = canvas.width;
  const h = canvas.height;
  ctx.clearRect(0, 0, w, h);

  const isLight = document.documentElement.getAttribute("data-theme") === "light";
  const gridColor = isLight ? "rgba(148,163,184,0.35)" : "rgba(51,65,85,0.45)";
  const textColor = isLight ? "#475569" : "#94a3b8";

  const pad = { top: 20, right: 20, bottom: 28, left: 50 };
  const plotW = w - pad.left - pad.right;
  const plotH = h - pad.top - pad.bottom;

  if (!points.length) {
    ctx.fillStyle = textColor;
    ctx.font = "14px Segoe UI";
    ctx.fillText("Chưa có dữ liệu lịch sử đo cho thiết bị này...", pad.left + 20, h / 2);
    return;
  }

  const vals = points.map(p => p.latencyMs || 0);
  const maxVal = Math.max(20, warningThreshold * 1.15, ...vals) * 1.12;

  ctx.strokeStyle = gridColor;
  ctx.lineWidth = 1;
  ctx.fillStyle = textColor;
  ctx.font = "11px Segoe UI";
  for (let i = 0; i <= 4; i++) {
    const y = pad.top + (plotH * i) / 4;
    const val = Math.round(maxVal * (1 - i / 4));
    ctx.beginPath(); ctx.moveTo(pad.left, y); ctx.lineTo(w - pad.right, y); ctx.stroke();
    ctx.fillText(`${val}ms`, 4, y + 4);
  }

  // Threshold dashed line
  const warnY = pad.top + plotH * (1 - Math.min(warningThreshold, maxVal) / maxVal);
  ctx.save();
  ctx.setLineDash([6, 5]);
  ctx.strokeStyle = "rgba(245, 158, 11, 0.78)";
  ctx.lineWidth = 1.4;
  ctx.beginPath(); ctx.moveTo(pad.left, warnY); ctx.lineTo(w - pad.right, warnY); ctx.stroke();
  ctx.restore();

  const stepX = points.length > 1 ? plotW / (points.length - 1) : plotW;
  const coords = points.map((p, idx) => ({
    x: pad.left + idx * stepX,
    y: pad.top + plotH * (1 - Math.min(p.latencyMs || 0, maxVal) / maxVal),
    status: p.status
  }));

  // Area gradient
  const grad = ctx.createLinearGradient(0, pad.top, 0, pad.top + plotH);
  grad.addColorStop(0, "rgba(56, 189, 248, 0.34)");
  grad.addColorStop(1, "rgba(56, 189, 248, 0.01)");
  ctx.beginPath();
  ctx.moveTo(coords[0].x, pad.top + plotH);
  coords.forEach(c => ctx.lineTo(c.x, c.y));
  ctx.lineTo(coords[coords.length - 1].x, pad.top + plotH);
  ctx.closePath();
  ctx.fillStyle = grad;
  ctx.fill();

  // Line
  ctx.beginPath();
  coords.forEach((c, idx) => idx === 0 ? ctx.moveTo(c.x, c.y) : ctx.lineTo(c.x, c.y));
  ctx.strokeStyle = "#38bdf8";
  ctx.lineWidth = 2.4;
  ctx.stroke();

  // Dots
  coords.forEach(c => {
    ctx.beginPath();
    ctx.arc(c.x, c.y, 3.4, 0, Math.PI * 2);
    ctx.fillStyle = c.status === "Offline" ? "#ef4444" : c.status === "Warning" ? "#f59e0b" : "#10b981";
    ctx.fill();
  });

  ctx.fillStyle = textColor;
  ctx.fillText(fmtTime(points[0].timestampUtc), pad.left, h - 7);
  ctx.fillText(fmtTime(points[points.length - 1].timestampUtc), w - pad.right - 54, h - 7);
}

function drawStatusDonut(data) {
  const canvas = $("statusDonut");
  const ctx = canvas.getContext("2d");
  const w = canvas.width, h = canvas.height;
  const cx = w / 2, cy = h / 2, r = 82, thickness = 22;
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
    ctx.beginPath(); ctx.arc(cx, cy, r, 0, Math.PI * 2);
    ctx.strokeStyle = "#334155"; ctx.lineWidth = thickness; ctx.stroke();
  } else {
    let start = -Math.PI / 2;
    slices.forEach(s => {
      if (s.val <= 0) return;
      const angle = (s.val / total) * Math.PI * 2;
      ctx.beginPath();
      ctx.arc(cx, cy, r, start, start + angle);
      ctx.strokeStyle = s.color;
      ctx.lineWidth = thickness;
      ctx.stroke();
      start += angle;
    });
  }

  const isLight = document.documentElement.getAttribute("data-theme") === "light";
  ctx.fillStyle = isLight ? "#0f172a" : "#f1f5f9";
  ctx.font = "bold 24px Segoe UI";
  ctx.textAlign = "center";
  ctx.fillText(`${data.averageUptimePercent ?? 100}%`, cx, cy + 4);
  ctx.fillStyle = "#94a3b8";
  ctx.font = "11px Segoe UI";
  ctx.fillText("SLA UPTIME", cx, cy + 22);

  $("donutLegend").innerHTML = slices.map(s => `
    <div class="legend-item">
      <span class="legend-left"><i class="dot ${s.cls}"></i>${s.label}</span>
      <strong>${s.val}</strong>
    </div>
  `).join("");
}

// ==================== LIVE NETWORK TOPOLOGY MAP ====================
function drawTopology() {
  const canvas = $("topologyCanvas");
  if (!canvas) return;
  const ctx = canvas.getContext("2d");
  const w = canvas.width, h = canvas.height;
  ctx.clearRect(0, 0, w, h);

  const isLight = document.documentElement.getAttribute("data-theme") === "light";
  const cx = w / 2, cy = h / 2;

  // Subtle concentric radar rings
  ctx.strokeStyle = isLight ? "rgba(148,163,184,0.28)" : "rgba(56,189,248,0.1)";
  ctx.lineWidth = 1;
  [120, 210].forEach(rad => {
    ctx.beginPath(); ctx.arc(cx, cy, rad, 0, Math.PI * 2); ctx.stroke();
  });

  const nodes = [];
  const items = [
    ...state.devices.map(d => ({ kind: "device", id: d.id, data: d })),
    ...state.agents.map(a => ({ kind: "agent", id: a.agentId, data: a }))
  ];

  const count = items.length;
  const rx = Math.min(w * 0.37, 340);
  const ry = Math.min(h * 0.37, 195);

  items.forEach((it, i) => {
    const angle = (i / Math.max(1, count)) * Math.PI * 2 - Math.PI / 2;
    const x = cx + Math.cos(angle) * rx;
    const y = cy + Math.sin(angle) * ry;
    nodes.push({ ...it, x, y, r: 24 });
  });
  state.topoNodes = nodes;

  // Draw links + animated pulse dots
  nodes.forEach((n, idx) => {
    const color = n.kind === "agent"
      ? (n.data.isOnline ? "#14b8a6" : "#ef4444")
      : !n.data.enabled ? "#64748b"
      : n.data.status === "Online" ? "#10b981"
      : n.data.status === "Warning" ? "#f59e0b" : "#ef4444";

    ctx.save();
    ctx.strokeStyle = color;
    ctx.globalAlpha = 0.65;
    ctx.lineWidth = state.selectedTopoNode?.id === n.id ? 3.2 : 1.8;
    if (n.kind === "device" && (n.data.status === "Warning" || !n.data.enabled)) {
      ctx.setLineDash([6, 4]);
    }
    ctx.beginPath(); ctx.moveTo(cx, cy); ctx.lineTo(n.x, n.y); ctx.stroke();
    ctx.restore();

    // Animated packet dot for active nodes
    const isActive = n.kind === "agent" ? n.data.isOnline : (n.data.enabled && n.data.status !== "Offline");
    if (isActive) {
      const t = (state.topoPulsePhase + idx * 0.17) % 1;
      const px = cx + (n.x - cx) * t;
      const py = cy + (n.y - cy) * t;
      ctx.beginPath(); ctx.arc(px, py, 3.5, 0, Math.PI * 2);
      ctx.fillStyle = color; ctx.fill();
    }

    // Edge label
    const edgeLabel = n.kind === "agent"
      ? `CPU ${n.data.cpuUsagePercent}%`
      : n.data.lastLatencyMs != null ? `${n.data.lastLatencyMs} ms` : (n.data.enabled ? n.data.status : "Paused");
    const mx = cx + (n.x - cx) * 0.54;
    const my = cy + (n.y - cy) * 0.54;
    ctx.font = "bold 10.5px Segoe UI";
    const tw = ctx.measureText(edgeLabel).width;
    ctx.fillStyle = isLight ? "rgba(255,255,255,0.9)" : "rgba(15,23,42,0.88)";
    ctx.fillRect(mx - tw / 2 - 4, my - 8, tw + 8, 16);
    ctx.fillStyle = color;
    ctx.textAlign = "center";
    ctx.fillText(edgeLabel, mx, my + 4);
  });

  // Draw center server node
  ctx.beginPath(); ctx.arc(cx, cy, 42, 0, Math.PI * 2);
  ctx.fillStyle = "rgba(56, 189, 248, 0.16)"; ctx.fill();
  ctx.beginPath(); ctx.arc(cx, cy, 32, 0, Math.PI * 2);
  ctx.fillStyle = "#0284c7"; ctx.fill();
  ctx.strokeStyle = "#7dd3fc"; ctx.lineWidth = 2.5; ctx.stroke();
  ctx.fillStyle = "#ffffff"; ctx.font = "bold 12px Segoe UI"; ctx.textAlign = "center";
  ctx.fillText("NetPulse", cx, cy - 2);
  ctx.font = "10px Segoe UI";
  ctx.fillText("CORE", cx, cy + 12);

  // Draw outer nodes
  nodes.forEach(n => {
    const color = n.kind === "agent"
      ? (n.data.isOnline ? "#14b8a6" : "#ef4444")
      : !n.data.enabled ? "#64748b"
      : n.data.status === "Online" ? "#10b981"
      : n.data.status === "Warning" ? "#f59e0b" : "#ef4444";

    const isSelected = state.selectedTopoNode?.id === n.id;
    ctx.beginPath(); ctx.arc(n.x, n.y, n.r + (isSelected ? 8 : 5), 0, Math.PI * 2);
    ctx.fillStyle = isSelected ? "rgba(56,189,248,0.28)" : "rgba(148,163,184,0.1)";
    ctx.fill();

    ctx.beginPath(); ctx.arc(n.x, n.y, n.r, 0, Math.PI * 2);
    ctx.fillStyle = isLight ? "#ffffff" : "#0f172a";
    ctx.fill();
    ctx.strokeStyle = color;
    ctx.lineWidth = isSelected ? 3.5 : 2.5;
    ctx.stroke();

    ctx.fillStyle = color;
    ctx.font = "bold 10px Segoe UI";
    ctx.textAlign = "center";
    const tag = n.kind === "agent" ? "AGENT" : n.data.protocol;
    ctx.fillText(tag, n.x, n.y + 4);

    // Node name below circle
    const label = (n.kind === "agent" ? n.data.displayName : n.data.name).slice(0, 22);
    ctx.fillStyle = isLight ? "#0f172a" : "#e2e8f0";
    ctx.font = "bold 11.5px Segoe UI";
    ctx.fillText(label, n.x, n.y + n.r + 16);
  });
}

$("topologyCanvas").addEventListener("click", (e) => {
  const canvas = $("topologyCanvas");
  const rect = canvas.getBoundingClientRect();
  const scaleX = canvas.width / rect.width;
  const scaleY = canvas.height / rect.height;
  const mx = (e.clientX - rect.left) * scaleX;
  const my = (e.clientY - rect.top) * scaleY;

  const hit = state.topoNodes.find(n => Math.hypot(mx - n.x, my - n.y) <= n.r + 10);
  if (hit) {
    state.selectedTopoNode = { kind: hit.kind, id: hit.id };
    drawTopology();
    refreshTopoInspector();
  }
});

function refreshTopoInspector() {
  const box = $("topoInspectorBody");
  if (!state.selectedTopoNode) return;
  if (state.selectedTopoNode.kind === "device") {
    const d = state.devices.find(x => x.id === state.selectedTopoNode.id);
    if (!d) return;
    box.innerHTML = `
      <div class="insp-card">
        <div style="display:flex;justify-content:space-between;align-items:center;">
          <strong>${escapeHtml(d.name)}</strong>
          <span class="badge badge-${d.enabled ? d.status : "Paused"}">${d.enabled ? d.status : "Paused"}</span>
        </div>
        <div class="insp-row"><span>Host / IP</span><strong class="mono">${escapeHtml(d.host)}</strong></div>
        <div class="insp-row"><span>IP phân giải</span><strong class="mono">${escapeHtml(d.resolvedIp || "-")}</strong></div>
        <div class="insp-row"><span>Giao thức</span><strong>${d.protocol}${d.port ? ":" + d.port : ""}</strong></div>
        <div class="insp-row"><span>Độ trễ TB</span><strong>${d.lastLatencyMs ?? "-"} ms</strong></div>
        <div class="insp-row"><span>Jitter / Mất gói</span><strong>${d.lastJitterMs ?? "-"} ms / ${d.lastPacketLossPercent ?? 0}%</strong></div>
        <div class="insp-row"><span>Độ mượt</span><span class="quality-pill ${qualityClass(d.qualityLabel)}">${escapeHtml(d.qualityLabel)}</span></div>
        <div class="insp-row"><span>Uptime SLA</span><strong>${d.uptimePercent}%</strong></div>
        <div style="font-size:0.76rem;color:var(--muted)">${escapeHtml(d.lastMessage || "")}</div>
        <div style="display:flex;gap:8px;margin-top:4px;">
          <button class="btn btn-xs btn-primary" onclick="checkDeviceNow('${d.id}')">Test ngay</button>
          <button class="btn btn-xs btn-secondary" onclick="openEditDevice('${d.id}')">Chỉnh sửa</button>
        </div>
      </div>
    `;
  } else {
    const a = state.agents.find(x => x.agentId === state.selectedTopoNode.id);
    if (!a) return;
    box.innerHTML = `
      <div class="insp-card">
        <div style="display:flex;justify-content:space-between;align-items:center;">
          <strong>${escapeHtml(a.displayName)}</strong>
          <span class="badge badge-${a.isOnline ? "Online" : "Offline"}">${a.isOnline ? "Online" : "Offline"}</span>
        </div>
        <div class="insp-row"><span>Hostname / IP</span><strong class="mono">${escapeHtml(a.ipAddress)}</strong></div>
        <div class="insp-row"><span>Hệ điều hành</span><strong>${escapeHtml(a.osDescription)}</strong></div>
        <div class="insp-row"><span>CPU Usage</span><strong>${a.cpuUsagePercent}%</strong></div>
        <div class="insp-row"><span>RAM Usage</span><strong>${a.memoryUsagePercent}% (${a.memoryUsedMb}/${a.memoryTotalMb} MB)</strong></div>
        <div class="insp-row"><span>Băng thông RX / TX</span><strong>${a.totalRxKBps} / ${a.totalTxKBps} KB/s</strong></div>
        <div class="insp-row"><span>Uptime</span><strong>${fmtUptime(a.uptimeSeconds)}</strong></div>
      </div>
    `;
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
  $("lanScanMeta").textContent =
    `Dải mạng: ${scan.subnetPrefix} | Máy này: ${scan.localIp} | Gateway: ${scan.gatewayIp || "-"} | Tìm thấy ${scan.onlineHostsCount} thiết bị sau ${scan.durationSeconds}s`;

  const tbody = $("lanTableBody");
  if (!scan.devices.length) {
    tbody.innerHTML = `<tr><td colspan="8" class="empty-cell">Không tìm thấy thiết bị phản hồi trong dải ${escapeHtml(scan.subnetPrefix)}.</td></tr>`;
    return;
  }

  tbody.innerHTML = scan.devices.map(d => {
    const isMonitored = monitoredSet.has(d.ipAddress);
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
        <td>${isMonitored
          ? `<span class="badge badge-Online">Đã giám sát</span>`
          : `<button class="btn btn-xs btn-primary" onclick="addDiscoveredDevice('${escapeJs(d.ipAddress)}','${escapeJs(name)}')">+ Giám sát</button>`}</td>
      </tr>
    `;
  }).join("");
}

$("btnLanScan").addEventListener("click", async () => {
  const subnet = $("lanSubnetInput").value.trim();
  $("btnLanScan").disabled = true;
  $("btnLanScan").textContent = "Đang quét 254 IP...";
  $("lanTableBody").innerHTML = `<tr><td colspan="8" class="empty-cell">Đang quét song song dải mạng LAN và đọc bảng ARP, vui lòng chờ 2–5 giây...</td></tr>`;
  try {
    const url = subnet ? `/api/monitoring/lan-scan?subnet=${encodeURIComponent(subnet)}` : "/api/monitoring/lan-scan";
    const res = await fetch(url, { method: "POST" });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const data = await res.json();
    state.lastLanScan = data;
    renderLanScanTable(data);
    showToast(`Quét LAN hoàn tất: tìm thấy ${data.onlineHostsCount} thiết bị!`, "ok");
  } catch (err) {
    $("lanTableBody").innerHTML = `<tr><td colspan="8" class="empty-cell">Lỗi quét LAN: ${escapeHtml(err.message)}</td></tr>`;
    showToast(`Lỗi quét LAN: ${err.message}`, "err");
  } finally {
    $("btnLanScan").disabled = false;
    $("btnLanScan").textContent = "Quét toàn bộ mạng LAN";
  }
});

async function addDiscoveredDevice(ip, name) {
  const res = await fetch("/api/devices", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ name, host: ip, group: "LAN Discovered", protocol: "ICMP", latencyWarningMs: 60, timeoutMs: 2000, pingCount: 4, enabled: true })
  });
  if (res.ok) {
    showToast(`Đã thêm ${name} (${ip}) vào giám sát!`, "ok");
    await fetchSummary();
  }
}
window.addDiscoveredDevice = addDiscoveredDevice;

// ==================== DIAGNOSTIC TOOLS (PROBE / PORT SCAN / DNS-SSL) ====================
$("probeProtocol").addEventListener("change", () => {
  $("probePort").style.display = $("probeProtocol").value === "TCP" ? "inline-block" : "none";
});

$("quickProbeForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const host = $("probeHost").value.trim();
  const protocol = $("probeProtocol").value;
  const port = $("probePort").value ? parseInt($("probePort").value, 10) : null;
  $("probeResult").innerHTML = `<div class="empty-cell">Đang thăm dò ${protocol} tới ${escapeHtml(host)}...</div>`;
  try {
    const res = await fetch("/api/monitoring/probe", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host, protocol, port, timeoutMs: 3500, pingCount: 4 })
    });
    const d = await res.json();
    $("probeResult").innerHTML = `
      <div class="kv-grid">
        <div class="kv-item"><span>Trạng thái</span><span class="badge badge-${d.status}">${d.status}</span></div>
        <div class="kv-item"><span>Độ mượt</span><span class="quality-pill ${qualityClass(d.qualityLabel)}">${escapeHtml(d.qualityLabel)}</span></div>
        <div class="kv-item"><span>IP phân giải</span><strong class="mono">${escapeHtml(d.resolvedIp || "-")}</strong></div>
        <div class="kv-item"><span>Avg / Min / Max</span><strong>${d.latencyMs ?? "-"} / ${d.minLatencyMs ?? "-"} / ${d.maxLatencyMs ?? "-"} ms</strong></div>
        <div class="kv-item"><span>Jitter / Mất gói</span><strong>${d.jitterMs ?? "-"} ms • ${d.packetLossPercent}%</strong></div>
        <div class="kv-item"><span>Gói nhận / gửi</span><strong>${d.packetsReceived} / ${d.packetsSent}</strong></div>
      </div>
      <div style="margin-top:10px;color:var(--muted);font-size:0.8rem;">${escapeHtml(d.message)}</div>
    `;
  } catch (err) {
    $("probeResult").textContent = `Lỗi: ${err.message}`;
  }
});

$("dnsSslForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const host = $("dnsSslHost").value.trim();
  const port = parseInt($("dnsSslPort").value, 10) || 443;
  $("btnDnsSsl").disabled = true;
  $("dnsSslResult").innerHTML = `<div class="empty-cell">Đang tra cứu DNS &amp; bắt tay TLS tới ${escapeHtml(host)}:${port}...</div>`;
  try {
    const res = await fetch("/api/monitoring/dns-ssl", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host, port })
    });
    const d = await res.json();
    const ipv4 = (d.iPv4Addresses || d.ipv4Addresses || []).join(", ") || "-";
    const ipv6 = (d.iPv6Addresses || d.ipv6Addresses || []).slice(0, 2).join(", ") || "-";
    $("dnsSslResult").innerHTML = `
      <div class="kv-grid">
        <div class="kv-item"><span>DNS Lookup</span><strong>${d.dnsLookupMs} ms</strong></div>
        <div class="kv-item"><span>IPv4 Records</span><strong class="mono">${escapeHtml(ipv4)}</strong></div>
        <div class="kv-item"><span>Trạng thái SSL</span><span class="quality-pill ${qualityClass(d.sslStatus)}">${escapeHtml(d.sslStatus || "-")}</span></div>
        <div class="kv-item"><span>Hạn chứng chỉ</span><strong>${d.hasSsl ? `${d.sslDaysRemaining} ngày (${fmtDateTime(d.sslNotAfterUtc)})` : (d.sslError || "-")}</strong></div>
        <div class="kv-item"><span>Giao thức TLS</span><strong>${escapeHtml(d.sslProtocol || "-")}</strong></div>
        <div class="kv-item"><span>IPv6</span><strong class="mono">${escapeHtml(ipv6)}</strong></div>
      </div>
      ${d.hasSsl ? `<div style="margin-top:10px;font-size:0.76rem;color:var(--muted);"><strong>Issuer:</strong> ${escapeHtml(d.sslIssuer)}<br/><strong>Subject:</strong> ${escapeHtml(d.sslSubject)}</div>` : ""}
    `;
  } catch (err) {
    $("dnsSslResult").textContent = `Lỗi phân tích: ${err.message}`;
  } finally {
    $("btnDnsSsl").disabled = false;
  }
});

$("portScanForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const host = $("portScanHost").value.trim();
  const ports = $("portScanPorts").value.trim();
  $("btnPortScan").disabled = true;
  $("btnPortScan").textContent = "Đang quét...";
  $("portScanGrid").innerHTML = `<div class="empty-cell">Đang quét song song các cổng TCP tới ${escapeHtml(host)}...</div>`;
  try {
    const res = await fetch("/api/monitoring/port-scan", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host, ports: ports || null, timeoutMs: 1200 })
    });
    const d = await res.json();
    $("portScanMeta").textContent = `Đích: ${d.host} (${d.resolvedIp || "-"}) — Mở ${d.openCount}/${d.totalScanned} cổng trong ${d.durationSeconds}s`;
    $("portScanGrid").innerHTML = (d.ports || []).map(p => `
      <div class="port-tile ${p.isOpen ? "open" : ""}">
        <div class="port-tile-top">
          <span class="port-num">:${p.port}</span>
          <span class="badge badge-${p.isOpen ? "Online" : "Paused"}">${p.isOpen ? "OPEN" : "Closed"}</span>
        </div>
        <div class="port-svc">${escapeHtml(p.serviceName)} ${p.latencyMs != null ? `• ${p.latencyMs} ms` : ""}</div>
      </div>
    `).join("");
    showToast(`Quét cổng hoàn tất: ${d.openCount} cổng mở!`, "ok");
  } catch (err) {
    $("portScanGrid").innerHTML = `<div class="empty-cell">Lỗi quét cổng: ${escapeHtml(err.message)}</div>`;
  } finally {
    $("btnPortScan").disabled = false;
    $("btnPortScan").textContent = "Quét cổng ngay";
  }
});

// ==================== CRUD & SETTINGS ACTIONS ====================
const toggleModal = (show) => $("deviceModal").classList.toggle("hidden", !show);

$("btnOpenAdd").addEventListener("click", () => {
  $("deviceForm").reset();
  $("devId").value = "";
  $("deviceModalTitle").textContent = "Thêm mục tiêu giám sát mới";
  $("btnSaveDevice").textContent = "Lưu & Kiểm tra ngay";
  toggleModal(true);
});

function openEditDevice(id) {
  const d = state.devices.find(x => x.id === id);
  if (!d) return;
  $("devId").value = d.id;
  $("devName").value = d.name;
  $("devHost").value = d.host;
  $("devGroup").value = d.group;
  $("devProtocol").value = d.protocol;
  $("devPort").value = d.port ?? "";
  $("devWarningMs").value = d.latencyWarningMs;
  $("devPingCount").value = d.pingCount || 4;
  $("deviceModalTitle").textContent = `Chỉnh sửa thiết bị: ${d.name}`;
  $("btnSaveDevice").textContent = "Cập nhật & Kiểm tra";
  toggleModal(true);
}
window.openEditDevice = openEditDevice;

$("btnCloseModal").addEventListener("click", () => toggleModal(false));
$("btnCancelModal").addEventListener("click", () => toggleModal(false));

$("deviceForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const id = $("devId").value.trim();
  const portVal = $("devPort").value;
  const payload = {
    name: $("devName").value.trim(),
    host: $("devHost").value.trim(),
    group: $("devGroup").value.trim() || "General",
    protocol: $("devProtocol").value,
    port: portVal ? parseInt(portVal, 10) : null,
    latencyWarningMs: parseInt($("devWarningMs").value, 10) || 200,
    timeoutMs: 3000,
    pingCount: parseInt($("devPingCount").value, 10) || 4,
    enabled: true
  };

  const url = id ? `/api/devices/${encodeURIComponent(id)}` : "/api/devices";
  const method = id ? "PUT" : "POST";
  const res = await fetch(url, {
    method,
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload)
  });

  if (!res.ok) {
    const err = await res.json().catch(() => ({}));
    showToast(err.message || "Không thể lưu thiết bị.", "err");
    return;
  }

  toggleModal(false);
  showToast(id ? "Đã cập nhật thiết bị thành công!" : "Đã thêm thiết bị mới!", "ok");
  await fetchSummary();
});

async function checkDeviceNow(id) {
  await fetch(`/api/devices/${encodeURIComponent(id)}/check`, { method: "POST" });
  showToast("Đã kiểm tra lại thiết bị!", "ok");
  await fetchSummary();
}
window.checkDeviceNow = checkDeviceNow;

async function toggleDevice(id) {
  const res = await fetch(`/api/devices/${encodeURIComponent(id)}/toggle`, { method: "POST" });
  if (res.ok) {
    const d = await res.json();
    showToast(d.enabled ? `Đã bật lại giám sát ${d.name}` : `Đã tạm dừng giám sát ${d.name}`, "info");
    await fetchSummary();
  }
}
window.toggleDevice = toggleDevice;

async function deleteDevice(id, name) {
  if (!confirm(`Xóa thiết bị "${name}" khỏi danh sách giám sát?`)) return;
  await fetch(`/api/devices/${encodeURIComponent(id)}`, { method: "DELETE" });
  if (state.selectedDeviceId === id) state.selectedDeviceId = null;
  showToast(`Đã xóa thiết bị ${name}`, "info");
  await fetchSummary();
}
window.deleteDevice = deleteDevice;

async function removeAgent(agentId) {
  if (!confirm(`Xóa Remote Agent "${agentId}" khỏi Dashboard?`)) return;
  await fetch(`/api/agents/${encodeURIComponent(agentId)}`, { method: "DELETE" });
  showToast(`Đã xóa Agent ${agentId}`, "info");
  await fetchSummary();
}
window.removeAgent = removeAgent;

async function ackAlert(id) {
  await fetch(`/api/monitoring/alerts/${encodeURIComponent(id)}/ack`, { method: "POST" });
  await fetchSummary();
}
window.ackAlert = ackAlert;

async function ackAllAlerts() {
  await fetch("/api/monitoring/alerts/ack-all", { method: "POST" });
  showToast("Đã xác nhận toàn bộ cảnh báo!", "ok");
  await fetchSummary();
}
$("btnAckAll").addEventListener("click", ackAllAlerts);
$("btnAckAllQuick").addEventListener("click", ackAllAlerts);

$("btnSweep").addEventListener("click", async () => {
  $("btnSweep").disabled = true;
  await fetch("/api/monitoring/sweep", { method: "POST" });
  $("btnSweep").disabled = false;
  showToast("Đã hoàn tất lượt quét toàn bộ thiết bị!", "ok");
  await fetchSummary();
});

$("btnCopyAgentCmd").addEventListener("click", async () => {
  try {
    await navigator.clipboard.writeText($("agentCmdText").textContent);
    showToast("Đã copy lệnh chạy Remote Agent!", "ok");
  } catch { showToast("Không copy được tự động, hãy bôi đen copy thủ công.", "err"); }
});

// Settings
async function loadSettingsForm() {
  try {
    const res = await fetch("/api/monitoring/settings");
    if (!res.ok) return;
    const s = await res.json();
    $("setInterval").value = s.checkIntervalSeconds;
    $("setTimeout").value = s.defaultTimeoutMs;
    $("setWebhookEnabled").checked = !!s.webhookEnabled;
    $("setWebhookUrl").value = s.webhookUrl || "";
    $("setNotifyWarn").checked = !!s.notifyOnWarning;
    $("setNotifyRec").checked = !!s.notifyOnRecovery;
  } catch { /* ignore */ }
}

$("settingsForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const payload = {
    checkIntervalSeconds: parseInt($("setInterval").value, 10) || 10,
    defaultTimeoutMs: parseInt($("setTimeout").value, 10) || 3000,
    webhookEnabled: $("setWebhookEnabled").checked,
    webhookUrl: $("setWebhookUrl").value.trim(),
    notifyOnWarning: $("setNotifyWarn").checked,
    notifyOnRecovery: $("setNotifyRec").checked
  };
  const res = await fetch("/api/monitoring/settings", {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload)
  });
  if (res.ok) {
    showToast("Đã lưu cấu hình hệ thống!", "ok");
    await fetchSummary();
  } else {
    showToast("Lưu cấu hình thất bại.", "err");
  }
});

$("btnTestWebhook").addEventListener("click", async () => {
  const webhookUrl = $("setWebhookUrl").value.trim();
  const res = await fetch("/api/monitoring/settings/test-webhook", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ webhookUrl })
  });
  const data = await res.json().catch(() => ({ message: "Lỗi không xác định" }));
  showToast(data.message || "Đã kiểm tra Webhook", res.ok ? "ok" : "err");
});

// Filter bindings
$("groupFilter").addEventListener("change", renderDevicesTable);
$("statusFilter").addEventListener("change", renderDevicesTable);
$("searchInput").addEventListener("input", renderDevicesTable);
$("alertSeverityFilter").addEventListener("change", renderAlerts);
$("chartDeviceSelect").addEventListener("change", () => selectDeviceForChart($("chartDeviceSelect").value));

// Initial load
fetch("/api/monitoring/lan-scan/last").then(r => r.status === 200 ? r.json() : null).then(d => {
  if (d) { state.lastLanScan = d; renderLanScanTable(d); }
}).catch(() => {});

fetchSummary();
state.pollTimer = setInterval(fetchSummary, 5000);
