# NetPulse v2.0 — Network Monitoring System

Hệ thống giám sát mạng thời gian thực được xây dựng trên nền tảng **ASP.NET Core (.NET 8.0)** kèm ứng dụng **Remote Monitoring Agent (.NET 8.0)** và giao diện **Web Dashboard (HTML5/CSS3/Vanilla JS)**, không cần cài đặt cơ sở dữ liệu ngoài.

## Tính năng nổi bật (v2.0)
- **Giám sát đa giao thức & Đo độ ổn định mạng**: Hỗ trợ **ICMP Ping đa gói** (mặc định 4 gói/lượt — tính Min/Avg/Max RTT, **Jitter / độ giật**, **Packet Loss %** và xếp hạng độ mượt *Xuất sắc / Tốt / Trung bình / Kém*), **TCP Port Check**, và **HTTP/HTTPS Health Check** kèm phân giải DNS.
- **Quét mạng LAN tự động (LAN Discovery & Stability Scanner)**: Quét song song 254 địa chỉ IP trong cùng subnet (`.1 – .254`) chỉ trong ~3 giây, đọc bảng ARP lấy **địa chỉ MAC**, phân giải **Hostname**, đánh giá Jitter & Mất gói và cho phép thêm vào giám sát chỉ bằng 1 click.
- **Remote Monitoring Agent (`src/NetworkMonitoring.Agent`)**: Ứng dụng nhẹ chạy trên các máy tính/server khác trong mạng LAN (Windows & Linux) để gửi trực tiếp **% CPU**, **RAM (MB & %)** và **tốc độ mạng thực RX/TX (KB/s)** về Dashboard trung tâm.
- **Dịch vụ chạy nền (Background Worker)**: Định kỳ quét song song tất cả mục tiêu theo chu kỳ cấu hình (`CheckIntervalSeconds`), tự động tính Uptime % và sinh cảnh báo chuyển trạng thái (*Host Offline*, *Network Degraded*, *Agent High Load*, *Recovered*).
- **Giám sát card mạng nội bộ (Local NIC Monitor)** & **Chẩn đoán nhanh (Quick Probe)** trực tiếp trên trình duyệt.

## Cấu trúc thư mục
```text
Network Monitoring/
├── NetworkMonitoring.sln
├── README.md
├── docs/
│   ├── Bao_Cao_Du_An_Network_Monitoring.docx   # Tài liệu báo cáo v2.0 & 5 sơ đồ
│   └── diagrams/                               # 5 sơ đồ kiến trúc/luồng PNG
└── src/
    ├── NetworkMonitoring.Web/                  # Máy chủ Web & API (cổng 5080)
    │   ├── Program.cs
    │   ├── appsettings.json
    │   ├── Models/                             # Device, CheckResult, AlertEvent, LanDiscovery, RemoteAgent...
    │   ├── Services/                           # Probe (Jitter), LanDiscovery, RemoteAgentStore, NIC, Alert, Worker
    │   ├── Controllers/                        # DevicesController, MonitoringController, AgentsController
    │   └── wwwroot/                            # Web Dashboard (HTML/CSS/JS)
    └── NetworkMonitoring.Agent/                # Ứng dụng Agent cài trên máy tính/server khác
        ├── Program.cs
        ├── SystemMetricsCollector.cs           # Đo CPU, RAM (Win32/Linux) & RX/TX NIC
        └── agent-config.json
```

## Hướng dẫn chạy dự án

### 1. Chạy Máy chủ Giám sát (NetPulse Server)
```powershell
dotnet build NetworkMonitoring.sln
dotnet run --project src/NetworkMonitoring.Web
```
Mở trình duyệt tại:
- Trên máy hiện tại: `http://localhost:5080`
- Từ máy khác trong cùng mạng LAN: `http://<IP-MAY-CHU>:5080` (ví dụ `http://192.168.1.177:5080`)

### 2. Chạy Remote Monitoring Agent (trên máy này để thử nghiệm hoặc trên máy tính khác)
```powershell
# Thử nghiệm ngay trên cùng máy chủ:
dotnet run --project src/NetworkMonitoring.Agent -- --server http://localhost:5080 --name "May-Chu-Test" --interval 5

# Chạy trên máy tính / server khác trong cùng mạng LAN:
dotnet run --project src/NetworkMonitoring.Agent -- --server http://<IP-MAY-CHU>:5080 --name "PC-PhongKeToan" --interval 5
```
*(Lưu ý: Nếu chạy Agent từ máy khác qua mạng LAN trên Windows, hãy cho phép cổng TCP `5080` qua Windows Firewall trên máy chủ.)*
