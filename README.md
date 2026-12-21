# NetPulse v3.0 — Network Monitoring System (NOC)

Hệ thống giám sát mạng thời gian thực chuẩn **NOC (Network Operations Center)** xây dựng trên nền tảng **ASP.NET Core (.NET 8.0)** kèm ứng dụng **Remote Monitoring Agent (.NET 8.0)** và giao diện **Web Dashboard hiện đại đa tab (Sidebar + Topology Map + Dark/Light Mode)**, không cần cài đặt cơ sở dữ liệu ngoài.

## Tính năng nổi bật (v3.0 — Phiên bản Đồ án)
- **Giao diện NOC hiện đại đa tab (Responsive Desktop & Mobile)**: Thanh điều hướng Sidebar 8 mục, chuyển đổi nhanh **Chế độ Tối / Sáng (Dark / Light Mode)**, thông báo Toast mượt mà, biểu đồ **SLA Donut Chart** và biểu đồ **Latency RTT Gradient Area**.
- **Bản đồ Sơ đồ Mạng Trực quan (Live Network Topology Map)**: Trực quan hóa kết nối thời gian thực từ Máy chủ NetPulse Core tới từng Thiết bị và Remote Agent (màu theo trạng thái Online/Warning/Offline, hiệu ứng gói tin chuyển động, nhấn vào từng nút mạng để xem chi tiết).
- **Quản lý Thiết bị đầy đủ (Full CRUD)**: Thêm mới, **Chỉnh sửa (Edit)**, **Tạm dừng / Tiếp tục (Pause / Resume)**, lọc theo nhóm/trạng thái, kiểm tra tức thời và xóa thiết bị.
- **Giám sát đa giao thức & Đo độ ổn định mạng**: Hỗ trợ **ICMP Ping đa gói** (mặc định 4 gói/lượt — tính Min/Avg/Max RTT, **Jitter / độ giật**, **Packet Loss %** và xếp hạng độ mượt *Xuất sắc / Tốt / Trung bình / Kém*), **TCP Port Check** và **HTTP/HTTPS Health Check**.
- **Bộ Công cụ Chẩn đoán Mạng (3-trong-1)**:
  - **Quick Probe đa gói** (ICMP / TCP / HTTP).
  - **TCP Port Scanner**: Quét song song 18 cổng phổ biến (FTP, SSH, DNS, HTTP, HTTPS, SQL, MySQL, RDP, Redis...) hoặc dải cổng tùy chỉnh.
  - **DNS & SSL/TLS Inspector**: Phân giải IPv4/IPv6 và kiểm tra tổ chức cấp, giao thức TLS và số ngày còn hiệu lực của chứng chỉ SSL.
- **Quét mạng LAN tự động (LAN Discovery)**: Quét song song 254 IP trong subnet (`.1 – .254`), đọc bảng ARP lấy **MAC**, phân giải **Hostname**, đo Jitter & Loss và thêm vào giám sát bằng 1 click.
- **Remote Monitoring Agent (`src/NetworkMonitoring.Agent`)**: Chạy trên máy tính/server Windows & Linux gửi trực tiếp **% CPU**, **RAM (MB & %)** và **băng thông thực RX/TX (KB/s)** về Dashboard trung tâm.
- **Cảnh báo Webhook, Cài đặt động & Xuất báo cáo CSV**: Thay đổi chu kỳ quét không cần restart, gửi cảnh báo tự động tới **Discord / Slack / Custom Webhook** kèm nút *Gửi thử Webhook*, và **xuất báo cáo CSV** (UTF-8 BOM tương thích Excel tiếng Việt) cho Thiết bị và Nhật ký Cảnh báo.

## Cấu trúc thư mục
```text
Network Monitoring/
├── Dockerfile                                  # Build Docker multi-stage (.NET 8.0, non-root, PORT động)
├── .dockerignore
├── NetworkMonitoring.sln
├── README.md
├── docs/
│   ├── Bao_Cao_Du_An_Network_Monitoring.docx   # Tài liệu báo cáo v2.0 & 5 sơ đồ
│   ├── DEPLOY_HUGGINGFACE.md                   # Hướng dẫn chi tiết deploy Hugging Face Spaces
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

---

### 3. Deploy lên Cloud bằng Docker (Chạy 24/7 khi tắt máy tính, mở trên mọi thiết bị)

Dự án đã cấu hình sẵn `Dockerfile` (tự nhận biến môi trường `PORT`, chạy bằng user non-root `UID 1000`, tự bật `CLOUD_MODE=true`).

> **Lưu ý khi chạy trong Container Cloud:** Các container miễn phí thường chặn gói **ICMP Ping** ra ngoài, vì vậy ở chế độ `CLOUD_MODE=true` hệ thống tự động khởi tạo 6 mục tiêu chuẩn **HTTP/HTTPS & TCP Port** (`1.1.1.1:443`, `8.8.8.8:53`, Google, GitHub, Cloudflare, Self Health). Các chức năng **HTTP/HTTPS Check**, **TCP Port Check** và **Remote Agent (CPU/RAM/RX/TX)** đều hoạt động bình thường 100%.

#### Cách A: Deploy bằng Docker lên Hugging Face Spaces
- **Đặc điểm:** Cấu hình container mạnh (**2 vCPU, 16 GB RAM**), thời gian chờ trước khi ngủ lâu (**48 giờ** không truy cập mới ngủ), có sẵn link HTTPS cố định (`https://<TEN_USER>-<TEN_SPACE>.hf.space`).
- **Lưu ý chính sách:** Hugging Face hiện yêu cầu gói **PRO** cho Docker Spaces (chỉ còn giữ miễn phí Static Spaces). Nếu bạn muốn deploy **miễn phí 100% không cần thẻ ngân hàng**, hãy dùng **Cách B (Render.com)** ngay bên dưới.
- **Các bước triển khai Hugging Face Spaces:**
  1. Tạo Space mới tại https://huggingface.co/new-space → chọn **SDK = `Docker` → `Blank`**.
  2. Thêm phần cấu hình đầu trang vào đầu `README.md` trên Space:
     ```yaml
     ---
     title: NetPulse Network Monitoring
     emoji: 📡
     colorFrom: blue
     colorTo: indigo
     sdk: docker
     app_port: 7860
     pinned: false
     ---
     ```
  3. Đẩy mã nguồn lên Space (tạo Access Token quyền `Write` tại https://huggingface.co/settings/tokens):
     ```powershell
     git init
     git add Dockerfile .dockerignore README.md src/NetworkMonitoring.Web
     git commit -m "Deploy NetPulse v2.0 to Hugging Face Spaces"
     git branch -M main
     git remote add hf https://huggingface.co/spaces/<TEN_USER>/netpulse-monitor
     git push -u hf main
     ```
  4. Chờ 1–2 phút đến trạng thái **`Running`**, sau đó truy cập `https://<TEN_USER>-netpulse-monitor.hf.space` (xem thêm chi tiết tại `docs/DEPLOY_HUGGINGFACE.md`).

#### Cách B: Deploy miễn phí 100% không cần thẻ trên Render.com (Docker — Khuyên dùng hiện tại)
- **Đặc điểm:** Miễn phí **750 giờ/tháng**, **không cần thẻ ngân hàng**, có sẵn link HTTPS cố định (`https://<ten-app>.onrender.com`), tự động nhận `Dockerfile` từ GitHub (cổng mặc định `10000`).
- **Các bước triển khai:**
  1. Đẩy mã nguồn dự án lên GitHub:
     ```bash
     git config --global user.name "<TEN_GITHUB>"
     git config --global user.email "<EMAIL_GITHUB>"
     git init
     git add .
     git commit -m "NetPulse Network Monitoring v2.0"
     git branch -M main
     git remote add origin https://github.com/<TEN_GITHUB>/Network-Monitoring.git
     git push -u origin main
     ```
  2. Đăng nhập https://render.com bằng tài khoản GitHub → bấm **`+ New`** → chọn **`Web Service`** → kết nối repository `Network-Monitoring`.
  3. Chọn cấu hình:
     - **Language:** `Docker`
     - **Branch:** `main`
     - **Region:** `Singapore (Southeast Asia)`
     - **Root Directory:** để trống
     - **Compute:** **`Free` (`$0 / month`)**
     - *(Tùy chọn)* **Health Check Path:** `/health`
  4. Bấm **`Deploy web service`**, chờ 2–3 phút đến khi trạng thái hiện **`Live`** rồi mở link `https://<ten-app>.onrender.com`.

#### Mẹo để trang web KHÔNG bị ngủ nữa trên Render Free (chạy 24/7 miễn phí)
Gói Free của Render sẽ tự tắt container sau **15 phút** không có người truy cập (nếu mở lại sau nhiều giờ có thể hiện tạm `502 Bad Gateway` trong lúc đang đánh thức — chỉ cần chờ 40–60 giây rồi bấm `F5`, hoặc vào Render Dashboard bấm **`Manual Deploy → Deploy latest commit`**).

Để trang web **luôn thức 24/7 không bị ngủ**, hãy cấu hình một bộ ping miễn phí gọi định kỳ vào endpoint `/health` (nhỏ hơn mốc 15 phút):
1. Đăng ký tài khoản miễn phí tại https://uptimerobot.com (hoặc https://cron-job.org).
2. Tạo một Monitor mới loại **HTTP(s)**:
   - **URL:** `https://<ten-app>.onrender.com/health` *(ví dụ: `https://network-monitoring-ejjg.onrender.com/health`)*
   - **Interval (chu kỳ):** `5 phút` hoặc `10 phút`
3. Lưu lại — Render sẽ nhận request đều đặn và giữ trang web chạy liên tục **24/7** trong hạn mức **750 giờ miễn phí/tháng** (đủ chạy trọn 31 ngày cho 1 web service).

#### Kết nối Remote Monitoring Agent từ máy tính cá nhân lên trang web Cloud
Sau khi deploy xong (lên Render hoặc Hugging Face Spaces), bạn vẫn có thể chạy Agent trên máy tính/server Windows hoặc Linux để gửi trực tiếp **% CPU, RAM và băng thông mạng RX/TX (KB/s)** lên Dashboard trực tuyến:
```powershell
dotnet run --project src/NetworkMonitoring.Agent -- --server https://<LINK-CLOUD-CUA-BAN> --name "May-Cua-Toi" --interval 5
```
