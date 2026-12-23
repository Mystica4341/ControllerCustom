# LKICK IO4 Bridge

Ứng dụng Windows (.NET 9 WPF) siêu nhẹ giúp sử dụng controller **LKICK H/W 5.3-D-DEV** (`VID_0CA3&PID_0021`, giả lập bo mạch **SEGA IO4** cho O.N.G.E.K.I.) để chơi các rhythm game PC khác với độ trễ cực thấp — **không sửa firmware**, giữ nguyên 100% khả năng chơi O.N.G.E.K.I.

## Tính năng chính
- **Đọc HID SEGA IO4 64-byte trực tiếp** (luồng đọc ưu tiên cao, hỗ trợ hot-plug tự động cắm/rút USB).
- **Xuất phím Win32 ScanCode (`SendInput`)** độ trễ dưới 1ms, hỗ trợ ref-count khi nhiều nút cùng map vào 1 phím (VD: 2 nút hông cùng bấm `Space` cho Muse Dash).
- **Cần gạt Analog (Lever) → Chuột X** với 3 chế độ theo từng profile:
  - `Off` (tắt cần gạt)
  - `Relative Mouse X` (tương đối, có Sensitivity, Deadzone, Smoothing, Đảo chiều, bộ tích lũy sub-pixel)
  - `Absolute Screen X` (ánh xạ 1:1 tọa độ X màn hình)
- **Tự động nhả HID hoàn toàn cho O.N.G.E.K.I.:** Khi phát hiện `mu3.exe`, `amdaemon.exe` hoặc tiến trình trong danh sách bảo vệ chạy, app đóng hẳn handle HID để tránh xung đột và tự kết nối lại khi thoát game.
- **Auto-Switch theo cửa sổ game** + chế độ `Force On` / `Paused` + thu gọn xuống **System Tray**.
- **Calib phần cứng & Raw HID Monitor:** Tự học bit từng nút, bắt trạng thái nghỉ Active-High/Low, calib biên độ Min/Max của cần gạt, xem hex 64-byte trực tiếp.

## 5 Profile dựng sẵn
1. **6K Mania / DJMAX 6B:** `L1..L3` → `S D F`, `R1..R3` → `J K L`, Side → `L-Shift / R-Shift`, Lever `Off`
2. **8K Mania / DJMAX 8B:** `L-Side + L1..L3` → `A S D F`, `R1..R3 + R-Side` → `J K L ;`, Lever `Off`
3. **4K + Lever (SDVX / Slider):** `L2 L3 R1 R2` → `D F J K`, `L1 / R3` → `C / M` (FX), Side → `L-Shift / R-Shift`, Lever `Relative Mouse X`
4. **Lever Mouse + 6 Keys:** `L1..L3` → `D F G`, `R1..R3` → `H J K`, Lever `Relative Mouse X`
5. **Muse Dash:** `L1..L3` → `S D F`, `R1..R3` → `J K L`, Side L/R → `Space` (Fever), Lever `Off`

## Cách chạy & build `.exe`

### Chạy trực tiếp từ source
```powershell
cd D:\Develop\Controller
dotnet run
```

### Build bản phát hành gọn nhẹ (`.exe`)
```powershell
cd D:\Develop\Controller
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\publish
```
File chạy nằm tại `D:\Develop\Controller\publish\LkickBridge.exe`.

## Hướng dẫn hiệu chỉnh nhanh lần đầu khi cắm LKICK
1. Cắm controller `LKICK` vào USB — đèn trạng thái ở góc trên sẽ chuyển xanh **LKICK Đã kết nối**.
2. Thử bấm từng nút trên controller và quan sát sơ đồ:
   - Nếu thấy tất cả nút đang sáng sẵn khi **không bấm**, vào tab **Calib phần cứng & Raw HID** → thả tay khỏi controller → bấm **Bắt trạng thái nghỉ** (đổi sang Active-Low tự động).
   - Nếu có nút nào lệch vị trí, bấm **Học nút** ở dòng tương ứng rồi bấm nút thật trên `LKICK`.
3. Để calib cần gạt: bấm **Bắt đầu Calib Lever** → gạt hết sang trái rồi hết sang phải → bấm **Lưu Min/Max**.
4. Nếu game đích chạy bằng quyền Administrator và không nhận phím, bấm nút **Chạy quyền Admin** ở góc phải trên cùng của app.
