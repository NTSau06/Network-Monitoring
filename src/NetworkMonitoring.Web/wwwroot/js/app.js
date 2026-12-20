const state = {
  devices: [],
  selectedDeviceId: null,
  lastLanScan: null,
  pollTimer: null
};

const els = {
  lastUpdated: document.getElementById("lastUpdated"),
  kpiTotal: document.getElementById("kpiTotal"),
  kpiOnline: document.getElementById("kpiOnline"),
  kpiWarning: document.getElementById("kpiWarning"),
  kpiOffline: document.getElementById("kpiOffline"),
  kpiLatency: document.getElementById("kpiLatency"),
  kpiJitterSub: document.getElementById("kpiJitterSub"),
  kpiAgents: document.getElementById("kpiAgents"),
  kpiAlerts: document.getElementById("kpiAlerts"),
  deviceTableBody: document.getElementById("deviceTableBody"),
  alertsList: document.getElementById("alertsList"),
  nicGrid: document.getElementById("nicGrid"),
  agentsGrid: document.getElementById("agentsGrid"),
  agentCmdText: document.getElementById("agentCmdText"),
  lanSubnetInput: document.getElementById("lanSubnetInput"),
  lanScanMeta: document.getElementById("lanScanMeta"),
  lanTableBody: document.getElementById("lanTableBody"),
  btnLanScan: document.getElementById("btnLanScan"),
  statusFilter: document.getElementById("statusFilter"),
  searchInput: document.getElementById("searchInput"),
  chartDeviceSelect: document.getElementById("chartDeviceSelect"),
  chartSubtitle: document.getElementById("chartSubtitle"),
  latencyChart: document.getElementById("latencyChart"),
  addModal: document.getElementById("addModal"),
  addDeviceForm: document.getElementById("addDeviceForm"),
  quickProbeForm: document.getElementById("quickProbeForm"),
  probeProtocol: document.getElementById("probeProtocol"),
  probePort: document.getElementById("probePort"),
  probeResult: document.getElementById("probeResult")
};

function fmtTime(iso) {
  if (!iso) return "-";
  return new Date(iso).toLocaleTimeString("vi-VN", { hour12: false });
}

function fmtBytes(bytes) {
  if (!bytes || bytes < 1024) return `${bytes || 0} B`;
  const units = ["KB", "MB", "GB", "TB"];
  let val = bytes / 1024;
  let idx = 0;
  while (val >= 1024 && idx < units.length - 1) {
    val /= 1024;
    idx++;
  }
  return `${val.toFixed(1)} ${units[idx]}`;
}

function fmtUptime(sec) {
  if (!sec || sec < 60) return `${sec || 0}s`;
  const h = Math.floor(sec / 3600);
  const m = Math.floor((sec % 3600) / 60);
  return h > 0 ? `${h}h ${m}m` : `${m}m`;
}

function qualityClass(label) {
  if (!label) return "q-neutral";
  if (label.includes("Xuất sắc")) return "q-excellent";
  if (label.includes("Tốt") || label.includes("ARP")) return "q-good";
  if (label.includes("Trung bình")) return "q-fair";
  if (label.includes("Kém") || label.includes("Mất") || label.includes("Lỗi")) return "q-poor";
  return "q-neutral";
}

function meterClass(pct) {
  if (pct >= 85) return "crit";
  if (pct >= 65) return "warn";
  return "";
}

async function fetchSummary() {
  try {
    const res = await fetch("/api/monitoring/summary");
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const data = await res.json();

    state.devices = data.devices || [];
    els.kpiTotal.textContent = data.totalDevices;
    els.kpiOnline.textContent = data.onlineCount;
    els.kpiWarning.textContent = data.warningCount;
    els.kpiOffline.textContent = data.offlineCount;
    els.kpiLatency.textContent = `${data.averageLatencyMs} ms`;
    els.kpiJitterSub.textContent = `Jitter TB: ${data.averageJitterMs ?? 0} ms`;
    els.kpiAgents.textContent = `${data.onlineAgentsCount ?? 0} / ${data.totalAgentsCount ?? 0}`;
    els.kpiAlerts.textContent = data.activeAlertsCount;
    els.lastUpdated.textContent = `Cập nhật: ${fmtTime(data.serverTimeUtc)} (chu kỳ ${data.checkIntervalSeconds}s)`;

    if (!state.selectedDeviceId && state.devices.length > 0) {
      state.selectedDeviceId = state.devices[0].id;
    }

    // Update suggested Agent command: use public URL on Cloud, or detected LAN IP locally
    const isLocalHost = window.location.hostname === "localhost" || window.location.hostname === "127.0.0.1";
    if (!isLocalHost) {
      els.agentCmdText.textContent = `dotnet run --project src/NetworkMonitoring.Agent -- --server ${window.location.origin} --name "May-Cua-Toi"`;
    } else {
      const activeNic = (data.interfaces || []).find(n =>
        n.operationalStatus === "Up" && n.ipAddress && n.ipAddress !== "-" && !n.ipAddress.startsWith("127."));
      if (activeNic) {
        els.agentCmdText.textContent = `dotnet run --project src/NetworkMonitoring.Agent -- --server http://${activeNic.ipAddress}:${window.location.port || 5080} --name "May-Khac"`;
      }
    }

    syncChartSelect();
    renderDevices();
    renderAlerts(data.recentAlerts || []);
    renderAgents(data.remoteAgents || []);
    renderInterfaces(data.interfaces || []);
    if (state.lastLanScan) renderLanScanTable(state.lastLanScan);

    if (state.selectedDeviceId) {
      await fetchDeviceHistory(state.selectedDeviceId);
    }
  } catch (err) {
    els.lastUpdated.textContent = `Lỗi kết nối API: ${err.message}`;
  }
}

function syncChartSelect() {
  const prev = els.chartDeviceSelect.value || state.selectedDeviceId;
  els.chartDeviceSelect.innerHTML = state.devices
    .map(d => `<option value="${d.id}">${escapeHtml(d.name)} (${escapeHtml(d.host)})</option>`)
    .join("");
  if (prev && state.devices.some(d => d.id === prev)) {
    els.chartDeviceSelect.value = prev;
    state.selectedDeviceId = prev;
  } else if (state.devices.length > 0) {
    state.selectedDeviceId = state.devices[0].id;
    els.chartDeviceSelect.value = state.selectedDeviceId;
  }
}

function renderDevices() {
  const filterStatus = els.statusFilter.value;
  const keyword = els.searchInput.value.trim().toLowerCase();

  const filtered = state.devices.filter(d => {
    if (filterStatus !== "ALL" && d.status !== filterStatus) return false;
    if (keyword) {
      const hay = `${d.name} ${d.host} ${d.resolvedIp || ""} ${d.group}`.toLowerCase();
      if (!hay.includes(keyword)) return false;
    }
    return true;
  });

  if (filtered.length === 0) {
    els.deviceTableBody.innerHTML = `<tr><td colspan="9" class="empty-cell">Không tìm thấy thiết bị phù hợp.</td></tr>`;
    return;
  }

  els.deviceTableBody.innerHTML = filtered.map(d => {
    const selected = d.id === state.selectedDeviceId ? "selected-row" : "";
    const protoLabel = d.port ? `${d.protocol}:${d.port}` : d.protocol;
    const latency = d.lastLatencyMs !== null && d.lastLatencyMs !== undefined ? `${d.lastLatencyMs} ms` : "-";
    const minMax = (d.lastMinLatencyMs !== null && d.lastMaxLatencyMs !== null && d.protocol === "ICMP")
      ? `<div style="font-size:0.72rem;color:#64748b">${d.lastMinLatencyMs}–${d.lastMaxLatencyMs} ms</div>` : "";
    const jitterVal = d.lastJitterMs !== null && d.lastJitterMs !== undefined ? `${d.lastJitterMs} ms` : "-";
    const lossVal = `${d.lastPacketLossPercent ?? 0}%`;
    const ipSub = d.resolvedIp && d.resolvedIp !== d.host ? `<div style="font-size:0.73rem;color:#64748b">${escapeHtml(d.resolvedIp)}</div>` : "";
    const qLabel = d.qualityLabel || "Chưa đo";

    return `
      <tr class="${selected}" data-id="${d.id}">
        <td><span class="badge badge-${d.status}">${d.status}</span></td>
        <td>
          <strong>${escapeHtml(d.name)}</strong>
          <div style="font-size:0.73rem;color:#94a3b8">${escapeHtml(d.group)}</div>
        </td>
        <td class="mono">${escapeHtml(d.host)}${ipSub}</td>
        <td><span class="proto-tag">${escapeHtml(protoLabel)}</span></td>
        <td><strong>${latency}</strong>${minMax}</td>
        <td>
          <div>Jitter: <strong>${jitterVal}</strong></div>
          <div style="font-size:0.73rem;color:${(d.lastPacketLossPercent || 0) > 0 ? "#f87171" : "#64748b"}">Loss: ${lossVal}</div>
        </td>
        <td><span class="quality-pill ${qualityClass(qLabel)}">${escapeHtml(qLabel)}</span></td>
        <td>${d.uptimePercent}%</td>
        <td style="white-space:nowrap;">
          <button class="btn btn-xs btn-secondary" onclick="event.stopPropagation(); checkDeviceNow('${d.id}')">Test</button>
          <button class="btn btn-xs btn-danger" onclick="event.stopPropagation(); deleteDevice('${d.id}', '${escapeJs(d.name)}')">Xóa</button>
        </td>
      </tr>
    `;
  }).join("");

  els.deviceTableBody.querySelectorAll("tr[data-id]").forEach(row => {
    row.addEventListener("click", () => {
      state.selectedDeviceId = row.dataset.id;
      els.chartDeviceSelect.value = state.selectedDeviceId;
      renderDevices();
      fetchDeviceHistory(state.selectedDeviceId);
    });
  });
}

function renderAlerts(alerts) {
  if (!alerts.length) {
    els.alertsList.innerHTML = `<div class="empty-cell">Hệ thống ổn định — chưa có cảnh báo.</div>`;
    return;
  }
  els.alertsList.innerHTML = alerts.map(a => `
    <div class="alert-item ${a.severity} ${a.acknowledged ? "acked" : ""}">
      <div class="alert-top">
        <span class="alert-title">[${a.severity}] ${escapeHtml(a.title)}</span>
        ${a.acknowledged
          ? `<span style="font-size:0.72rem;color:#64748b">Đã xác nhận</span>`
          : `<button class="btn btn-xs btn-secondary" onclick="ackAlert('${a.id}')">ACK</button>`}
      </div>
      <div class="alert-msg">${escapeHtml(a.message)}</div>
      <div class="alert-meta">
        <span>${escapeHtml(a.host)}</span>
        <span>${fmtTime(a.createdAtUtc)}</span>
      </div>
    </div>
  `).join("");
}

function renderAgents(agents) {
  if (!agents.length) {
    els.agentsGrid.innerHTML = `<div class="empty-cell">Chưa có Remote Agent nào kết nối. Hãy chạy lệnh Agent ở trên (trên máy này để thử nghiệm hoặc trên máy khác trong LAN) để xem CPU, RAM và băng thông RX/TX trực tiếp!</div>`;
    return;
  }

  els.agentsGrid.innerHTML = agents.map(a => `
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
        <div class="meter-label"><span>RAM Usage (${a.memoryUsedMb} / ${a.memoryTotalMb} MB)</span><strong>${a.memoryUsagePercent}%</strong></div>
        <div class="meter-track"><div class="meter-fill ${meterClass(a.memoryUsagePercent)}" style="width:${Math.min(100, a.memoryUsagePercent)}%"></div></div>
      </div>

      <div class="nic-stats">
        <div class="nic-stat-box">
          <span>RX (Tải xuống thực)</span>
          <strong>${a.totalRxKBps} KB/s</strong>
        </div>
        <div class="nic-stat-box">
          <span>TX (Tải lên thực)</span>
          <strong>${a.totalTxKBps} KB/s</strong>
        </div>
      </div>
      <div class="agent-sub" style="text-align:right;">Heartbeat cuối: ${fmtTime(a.lastSeenUtc)}</div>
    </div>
  `).join("");
}

function renderLanScanTable(scan) {
  if (!scan || !scan.devices) return;
  const monitoredSet = new Set(state.devices.flatMap(d => [d.host, d.resolvedIp || ""]));

  els.lanScanMeta.textContent =
    `Dải mạng: ${scan.subnetPrefix} | Máy này: ${scan.localIp} | Gateway: ${scan.gatewayIp || "-"} | Tìm thấy ${scan.onlineHostsCount} thiết bị sau ${scan.durationSeconds}s (lúc ${fmtTime(scan.completedAtUtc)})`;

  if (scan.devices.length === 0) {
    els.lanTableBody.innerHTML = `<tr><td colspan="8" class="empty-cell">Không phát hiện thiết bị nào phản hồi trong dải ${escapeHtml(scan.subnetPrefix)}.</td></tr>`;
    return;
  }

  els.lanTableBody.innerHTML = scan.devices.map(d => {
    const isMonitored = monitoredSet.has(d.ipAddress);
    const roleBadges = `${d.isGateway ? '<span class="role-tag">Router / GW</span>' : ''}${d.isLocalHost ? '<span class="role-tag">Máy này</span>' : ''}`;
    const suggestedName = d.isGateway ? "Router Gateway"
      : d.isLocalHost ? `PC (${d.hostname !== "-" ? d.hostname : d.ipAddress})`
      : d.hostname !== "-" ? d.hostname : `LAN Device ${d.ipAddress}`;

    return `
      <tr>
        <td class="mono"><strong>${escapeHtml(d.ipAddress)}</strong>${roleBadges}</td>
        <td class="mono">${escapeHtml(d.macAddress)}</td>
        <td>${escapeHtml(d.hostname)}</td>
        <td><strong>${d.latencyMs > 0 ? d.latencyMs + " ms" : "ARP"}</strong></td>
        <td>${d.jitterMs} ms</td>
        <td>${d.packetLossPercent}%</td>
        <td><span class="quality-pill ${qualityClass(d.qualityLabel)}">${escapeHtml(d.qualityLabel)}</span></td>
        <td>
          ${isMonitored
            ? `<span class="badge badge-Online">Đã giám sát</span>`
            : `<button class="btn btn-xs btn-primary" onclick="addDiscoveredDevice('${escapeJs(d.ipAddress)}', '${escapeJs(suggestedName)}')">+ Giám sát</button>`}
        </td>
      </tr>
    `;
  }).join("");
}

function renderInterfaces(interfaces) {
  if (!interfaces.length) {
    els.nicGrid.innerHTML = `<div class="empty-cell">Không đọc được thông số card mạng.</div>`;
    return;
  }
  els.nicGrid.innerHTML = interfaces.slice(0, 6).map(n => `
    <div class="nic-card">
      <div class="nic-head">
        <span class="nic-name">${escapeHtml(n.name)}</span>
        <span class="badge badge-${n.operationalStatus === "Up" ? "Online" : "Offline"}">${escapeHtml(n.operationalStatus)}</span>
      </div>
      <div class="nic-desc">${escapeHtml(n.description)}</div>
      <div class="nic-desc">IPv4: <strong>${escapeHtml(n.ipAddress)}</strong> | Link: ${n.linkSpeedMbps} Mbps</div>
      <div class="nic-stats">
        <div class="nic-stat-box">
          <span>RX (Tải xuống)</span>
          <strong>${n.rxKBps} KB/s</strong>
          <span>Tổng: ${fmtBytes(n.totalBytesReceived)}</span>
        </div>
        <div class="nic-stat-box">
          <span>TX (Tải lên)</span>
          <strong>${n.txKBps} KB/s</strong>
          <span>Tổng: ${fmtBytes(n.totalBytesSent)}</span>
        </div>
      </div>
    </div>
  `).join("");
}

async function fetchDeviceHistory(deviceId) {
  try {
    const res = await fetch(`/api/devices/${encodeURIComponent(deviceId)}/history?limit=40`);
    if (!res.ok) return;
    const history = await res.json();
    const dev = state.devices.find(d => d.id === deviceId);
    els.chartSubtitle.textContent = dev
      ? `${dev.name} (${dev.host}) — Ngưỡng: ${dev.latencyWarningMs} ms | Jitter gần nhất: ${dev.lastJitterMs ?? 0} ms | ${history.length} mẫu`
      : `Lịch sử đo (${history.length} mẫu)`;
    drawLatencyChart(history, dev ? dev.latencyWarningMs : 150);
  } catch { /* ignore */ }
}

function drawLatencyChart(points, warningThreshold) {
  const canvas = els.latencyChart;
  const ctx = canvas.getContext("2d");
  const w = canvas.width;
  const h = canvas.height;
  ctx.clearRect(0, 0, w, h);

  const pad = { top: 20, right: 20, bottom: 28, left: 48 };
  const plotW = w - pad.left - pad.right;
  const plotH = h - pad.top - pad.bottom;

  if (!points.length) {
    ctx.fillStyle = "#94a3b8";
    ctx.font = "14px Segoe UI";
    ctx.fillText("Chưa có dữ liệu lịch sử đo cho thiết bị này...", pad.left + 20, h / 2);
    return;
  }

  const validLatencies = points.map(p => p.latencyMs || 0);
  const maxVal = Math.max(20, warningThreshold * 1.15, ...validLatencies) * 1.1;

  ctx.strokeStyle = "#1e293b";
  ctx.lineWidth = 1;
  ctx.fillStyle = "#64748b";
  ctx.font = "11px Segoe UI";
  for (let i = 0; i <= 4; i++) {
    const y = pad.top + (plotH * i) / 4;
    const val = Math.round(maxVal * (1 - i / 4));
    ctx.beginPath();
    ctx.moveTo(pad.left, y);
    ctx.lineTo(w - pad.right, y);
    ctx.stroke();
    ctx.fillText(`${val}ms`, 4, y + 4);
  }

  const warnY = pad.top + plotH * (1 - Math.min(warningThreshold, maxVal) / maxVal);
  ctx.save();
  ctx.setLineDash([5, 5]);
  ctx.strokeStyle = "rgba(245, 158, 11, 0.7)";
  ctx.beginPath();
  ctx.moveTo(pad.left, warnY);
  ctx.lineTo(w - pad.right, warnY);
  ctx.stroke();
  ctx.restore();

  const stepX = points.length > 1 ? plotW / (points.length - 1) : plotW;
  ctx.beginPath();
  points.forEach((p, idx) => {
    const x = pad.left + idx * stepX;
    const val = p.latencyMs || 0;
    const y = pad.top + plotH * (1 - Math.min(val, maxVal) / maxVal);
    if (idx === 0) ctx.moveTo(x, y);
    else ctx.lineTo(x, y);
  });
  ctx.strokeStyle = "#38bdf8";
  ctx.lineWidth = 2.2;
  ctx.stroke();

  points.forEach((p, idx) => {
    const x = pad.left + idx * stepX;
    const val = p.latencyMs || 0;
    const y = pad.top + plotH * (1 - Math.min(val, maxVal) / maxVal);
    ctx.beginPath();
    ctx.arc(x, y, 3.3, 0, Math.PI * 2);
    ctx.fillStyle = p.status === "Offline" ? "#ef4444" : p.status === "Warning" ? "#f59e0b" : "#10b981";
    ctx.fill();
  });

  ctx.fillStyle = "#94a3b8";
  ctx.fillText(fmtTime(points[0].timestampUtc), pad.left, h - 7);
  ctx.fillText(fmtTime(points[points.length - 1].timestampUtc), w - pad.right - 52, h - 7);
}

async function runLanScan() {
  const subnet = els.lanSubnetInput.value.trim();
  els.btnLanScan.disabled = true;
  els.btnLanScan.textContent = "Đang quét 254 IP...";
  els.lanTableBody.innerHTML = `<tr><td colspan="8" class="empty-cell">Đang quét song song dải mạng LAN và đọc bảng ARP, vui lòng chờ 2–5 giây...</td></tr>`;

  try {
    const url = subnet ? `/api/monitoring/lan-scan?subnet=${encodeURIComponent(subnet)}` : "/api/monitoring/lan-scan";
    const res = await fetch(url, { method: "POST" });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const data = await res.json();
    state.lastLanScan = data;
    renderLanScanTable(data);
  } catch (err) {
    els.lanTableBody.innerHTML = `<tr><td colspan="8" class="empty-cell">Lỗi khi quét mạng LAN: ${escapeHtml(err.message)}</td></tr>`;
  } finally {
    els.btnLanScan.disabled = false;
    els.btnLanScan.textContent = "Quét toàn bộ mạng LAN";
  }
}

async function addDiscoveredDevice(ip, name) {
  const payload = {
    name,
    host: ip,
    group: "LAN Discovered",
    protocol: "ICMP",
    latencyWarningMs: 60,
    timeoutMs: 2000,
    pingCount: 4,
    enabled: true
  };
  const res = await fetch("/api/devices", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload)
  });
  if (res.ok) {
    await fetchSummary();
  }
}

async function checkDeviceNow(id) {
  await fetch(`/api/devices/${encodeURIComponent(id)}/check`, { method: "POST" });
  await fetchSummary();
}

async function deleteDevice(id, name) {
  if (!confirm(`Xóa thiết bị "${name}" khỏi danh sách giám sát?`)) return;
  await fetch(`/api/devices/${encodeURIComponent(id)}`, { method: "DELETE" });
  if (state.selectedDeviceId === id) state.selectedDeviceId = null;
  await fetchSummary();
}

async function removeAgent(agentId) {
  if (!confirm(`Xóa Remote Agent "${agentId}" khỏi Dashboard?`)) return;
  await fetch(`/api/agents/${encodeURIComponent(agentId)}`, { method: "DELETE" });
  await fetchSummary();
}

async function ackAlert(id) {
  await fetch(`/api/monitoring/alerts/${encodeURIComponent(id)}/ack`, { method: "POST" });
  await fetchSummary();
}

els.btnLanScan.addEventListener("click", runLanScan);
document.getElementById("btnScrollLan").addEventListener("click", () => {
  document.getElementById("lanSection").scrollIntoView({ behavior: "smooth" });
  runLanScan();
});

document.getElementById("btnCopyAgentCmd").addEventListener("click", async () => {
  try {
    await navigator.clipboard.writeText(els.agentCmdText.textContent);
    const btn = document.getElementById("btnCopyAgentCmd");
    btn.textContent = "Đã copy!";
    setTimeout(() => { btn.textContent = "Copy lệnh"; }, 1800);
  } catch { /* ignore */ }
});

document.getElementById("btnSweep").addEventListener("click", async () => {
  await fetch("/api/monitoring/sweep", { method: "POST" });
  await fetchSummary();
});

document.getElementById("btnAckAll").addEventListener("click", async () => {
  await fetch("/api/monitoring/alerts/ack-all", { method: "POST" });
  await fetchSummary();
});

els.statusFilter.addEventListener("change", renderDevices);
els.searchInput.addEventListener("input", renderDevices);
els.chartDeviceSelect.addEventListener("change", () => {
  state.selectedDeviceId = els.chartDeviceSelect.value;
  renderDevices();
  fetchDeviceHistory(state.selectedDeviceId);
});

const toggleModal = (show) => els.addModal.classList.toggle("hidden", !show);
document.getElementById("btnOpenAdd").addEventListener("click", () => toggleModal(true));
document.getElementById("btnCloseModal").addEventListener("click", () => toggleModal(false));
document.getElementById("btnCancelModal").addEventListener("click", () => toggleModal(false));

els.addDeviceForm.addEventListener("submit", async (e) => {
  e.preventDefault();
  const portVal = document.getElementById("devPort").value;
  const payload = {
    name: document.getElementById("devName").value.trim(),
    host: document.getElementById("devHost").value.trim(),
    group: document.getElementById("devGroup").value.trim() || "LAN Devices",
    protocol: document.getElementById("devProtocol").value,
    port: portVal ? parseInt(portVal, 10) : null,
    latencyWarningMs: parseInt(document.getElementById("devWarningMs").value, 10) || 150,
    timeoutMs: 3000,
    pingCount: parseInt(document.getElementById("devPingCount").value, 10) || 4,
    enabled: true
  };

  const res = await fetch("/api/devices", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload)
  });

  if (!res.ok) {
    const err = await res.json().catch(() => ({}));
    alert(err.message || "Không thể thêm thiết bị.");
    return;
  }

  els.addDeviceForm.reset();
  toggleModal(false);
  await fetchSummary();
});

els.probeProtocol.addEventListener("change", () => {
  els.probePort.style.display = els.probeProtocol.value === "TCP" ? "inline-block" : "none";
});

els.quickProbeForm.addEventListener("submit", async (e) => {
  e.preventDefault();
  const host = document.getElementById("probeHost").value.trim();
  const protocol = els.probeProtocol.value;
  const port = els.probePort.value ? parseInt(els.probePort.value, 10) : null;

  els.probeResult.textContent = `Đang thăm dò ${protocol} tới ${host}...`;
  try {
    const res = await fetch("/api/monitoring/probe", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ host, protocol, port, timeoutMs: 3000, pingCount: 4 })
    });
    const data = await res.json();
    els.probeResult.textContent =
      `Mục tiêu     : ${host} (${protocol}${port ? ":" + port : ""})\n` +
      `Trạng thái   : ${data.status} — Độ mượt: ${data.qualityLabel}\n` +
      `IP phân giải : ${data.resolvedIp || "-"}\n` +
      `Độ trễ RTT   : Avg ${data.latencyMs ?? "-"} ms (Min ${data.minLatencyMs ?? "-"} / Max ${data.maxLatencyMs ?? "-"} ms)\n` +
      `Độ giật      : Jitter ${data.jitterMs ?? "-"} ms\n` +
      `Gói tin      : Nhận ${data.packetsReceived}/${data.packetsSent} (Mất gói: ${data.packetLossPercent}%)\n` +
      `Chi tiết     : ${data.message}`;
  } catch (err) {
    els.probeResult.textContent = `Lỗi khi thực hiện Quick Probe: ${err.message}`;
  }
});

function escapeHtml(str) {
  return String(str ?? "").replace(/[&<>"']/g, m => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;"
  })[m]);
}

function escapeJs(str) {
  return String(str ?? "").replace(/'/g, "\\'");
}

// Load last LAN scan if cached on server
fetch("/api/monitoring/lan-scan/last").then(r => r.status === 200 ? r.json() : null).then(d => {
  if (d) { state.lastLanScan = d; renderLanScanTable(d); }
}).catch(() => {});

fetchSummary();
state.pollTimer = setInterval(fetchSummary, 5000);
