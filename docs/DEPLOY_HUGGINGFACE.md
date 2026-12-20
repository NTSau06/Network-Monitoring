# Hướng dẫn Deploy NetPulse miễn phí lên Hugging Face Spaces (Docker)

Chạy trang web **NetPulse Network Monitoring** 24/7 trên đám mây hoàn toàn miễn phí (**2 vCPU / 16 GB RAM, không cần thẻ ngân hàng, 48 giờ mới tự ngủ**) để truy cập trên điện thoại và mọi thiết bị ngay cả khi bạn tắt máy tính.

---

## Bước 1: Tạo tài khoản & Space mới trên Hugging Face
1. Truy cập https://huggingface.co/join và đăng ký tài khoản miễn phí (chỉ cần Email).
2. Vào https://huggingface.co/new-space để tạo Space mới:
   - **Space name:** đặt tên tùy ý, ví dụ `netpulse-monitor`
   - **License:** chọn `MIT` (tùy chọn)
   - **Select the Space SDK:** chọn **`Docker`** → chọn mẫu **`Blank`**
   - **Space hardware:** giữ nguyên **`CPU basic · 2 vCPU · 16 GB · FREE`**
   - **Visibility:** chọn `Public` (hoặc `Private` nếu chỉ muốn riêng bạn xem)
   - Nhấn **`Create Space`**.

---

## Bước 2: Đẩy mã nguồn lên Hugging Face Spaces

Bạn có thể chọn **1 trong 2 cách** sau:

### Cách A: Đẩy nhanh bằng Git trong PowerShell (Khuyên dùng)
1. Tạo Access Token có quyền ghi tại: https://huggingface.co/settings/tokens → nhấn **`+ Create new token`** → chọn tab **`Write`** → đặt tên `deploy-space` → copy chuỗi `hf_...`.
2. Mở PowerShell tại thư mục gốc dự án `c:\Users\ADMIN\Desktop\Project\Network Monitoring` và chạy:
   ```powershell
   git init
   git add Dockerfile .dockerignore README.md src/NetworkMonitoring.Web
   git commit -m "Deploy NetPulse v2.0 to Hugging Face Spaces"
   git branch -M main
   git remote add hf https://huggingface.co/spaces/<TEN_USER_CUA_BAN>/netpulse-monitor
   git push -u hf main
   ```
   *(Khi Git hỏi `Username` thì nhập tên tài khoản Hugging Face của bạn; khi hỏi `Password` thì dán mã token `hf_...` vừa tạo.)*

### Cách B: Upload trực tiếp trên trình duyệt (Không cần dùng Git)
1. Trong trang Space vừa tạo, nhấn tab **`Files`** → **`+ Add file`** → **`Upload files`**.
2. Kéo thả lần lượt:
   - `Dockerfile`
   - `.dockerignore`
   - `README.md` (chọn ghi đè file `README.md` mặc định vì file của dự án đã có sẵn cấu hình `sdk: docker` và `app_port: 7860`)
   - Toàn bộ thư mục `src/NetworkMonitoring.Web`
3. Nhấn **`Commit changes to main`**.

---

## Bước 3: Chờ Build và Mở trang web trên mọi thiết bị
1. Chuyển sang tab **`App`** (hoặc xem log build ở nút **`Logs`**). Hugging Face sẽ tự động build Docker image .NET 8 trong khoảng **1 – 2 phút**.
2. Khi trạng thái chuyển sang **`Running`** (màu xanh), trang web của bạn đã hoạt động 24/7 tại link cố định:
   - Dạng nhúng trong HF: `https://huggingface.co/spaces/<TEN_USER>/netpulse-monitor`
   - **Link trực tiếp toàn màn hình (mở cực đẹp trên điện thoại/PC):**
     `https://<TEN_USER>-netpulse-monitor.hf.space`

---

## Bước 4: (Tùy chọn) Kết nối Remote Agent từ máy tính của bạn lên trang web Cloud
Dù máy chủ đang chạy trên Hugging Face, bạn vẫn có thể cho máy tính Windows/Linux của mình gửi trực tiếp **CPU %, RAM, tốc độ mạng RX/TX (KB/s)** lên Dashboard đám mây:

```powershell
dotnet run --project src/NetworkMonitoring.Agent -- --server https://<TEN_USER>-netpulse-monitor.hf.space --name "Laptop-Cua-Toi" --interval 5
```

*(Hoặc bấm nút **`Copy lệnh`** ngay trong mục **Remote Monitoring Agents** trên giao diện trang web đã deploy.)*

---

## Lưu ý khi vận hành trên Hugging Face Spaces Free
- Khi chạy trong `Dockerfile`, dự án tự bật `CLOUD_MODE=true` và `PORT=7860`, tự động giám sát sẵn 6 mục tiêu chuẩn Cloud (HTTP/HTTPS & TCP Port — hoạt động 100% vì không bị container chặn ICMP).
- Nếu bạn bật máy sau 48 giờ không có ai truy cập, trang sẽ mất khoảng 20–30 giây để tự khởi động lại.
