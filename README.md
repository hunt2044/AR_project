# AR Globe

AR Globe là ứng dụng học Địa lí trên Android. Khi bạn hướng camera vào ảnh đánh dấu (marker), ứng dụng hiển thị quả địa cầu 3D. Bạn có thể kéo để xoay, chụm hai ngón tay để thu phóng, tìm kiếm địa danh hoặc chạm vào bản đồ để xem thông tin.

Ứng dụng có 6 lớp bản đồ về vị trí địa lí, mật độ dân số, tỉ lệ dân đô thị, đô thị lớn, Liên minh châu Âu và các khu vực châu Á.

## Tải ứng dụng

**[Bản phát hành v0.1.0](https://github.com/hunt2044/AR_project/releases/tag/v0.1.0)** · [Tải APK](https://github.com/hunt2044/AR_project/releases/download/v0.1.0/ARGlobe.apk) · [Tải ảnh marker](https://github.com/hunt2044/AR_project/releases/download/v0.1.0/marker.jpg)

Để dùng thử, cài `ARGlobe.apk` trên điện thoại, mở ứng dụng và cấp quyền camera. Hướng camera vào toàn bộ ảnh marker đã in để thấy quả địa cầu. Bạn có thể bỏ qua các bước cài đặt Unity bên dưới.

## Yêu cầu để chạy ứng dụng

- Điện thoại **ARM64** chạy **Android 10 (API 29) trở lên**.
- Camera sau hoạt động và ứng dụng được cấp quyền sử dụng camera.
- Màn hình hỗ trợ cảm ứng đa điểm để thu phóng bằng hai ngón tay.
- [Ảnh marker](Assets/Editor/Vuforia/ImageTargetTextures/ar_project/marker_scaled.jpg) in rộng **20 cm**, giữ nguyên tỉ lệ. Đặt ảnh trên mặt phẳng đủ sáng để camera dễ nhận diện.

## Cài đặt dự án trên máy tính

1. Cài [Git](https://git-scm.com/) và [Git LFS](https://git-lfs.com/). Trong Unity Hub, cài **Unity 6000.6.4f1** kèm **Android Build Support**, **Android SDK & NDK Tools** và **OpenJDK**.
2. Mở terminal và chạy các lệnh sau để tải mã nguồn, ảnh và gói Vuforia Engine 11.4.4.

   ```bash
   git lfs install
   git clone https://github.com/hunt2044/AR_project.git
   cd AR_project
   git lfs pull
   ```

3. Mở thư mục `AR_project` bằng Unity Hub và chờ Unity nhập tài nguyên. Nếu Unity hỏi bật Input System mới, chọn **No** để giữ Input Manager.
4. Tạo khóa riêng trên [Vuforia Developer Portal](https://developer.vuforia.com/). Trong Unity, mở **Window → Vuforia Configuration** và dán khóa vào **App License Key**. Tệp cấu hình chứa khóa đã được loại khỏi Git. Không chia sẻ khóa công khai.

## Build và chạy từ Unity

1. Bật gỡ lỗi USB trên điện thoại. Kết nối điện thoại với máy tính và cho phép gỡ lỗi khi được hỏi.
2. Trong Unity, mở [Assets/Scenes/Main.unity](Assets/Scenes/Main.unity). Vào **File → Build Profiles**, chọn **Android** rồi nhấn **Switch Profile** nếu Android chưa được chọn làm nền tảng hiện tại.
3. Chọn điện thoại trong **Run Device**, nhấn **Build and Run** và chọn nơi lưu APK. Unity sẽ cài và mở ứng dụng trên điện thoại.
4. Cấp quyền camera cho ứng dụng rồi hướng camera vào toàn bộ ảnh marker để thấy quả địa cầu.

Nếu Unity trên Linux báo thiếu `VuforiaEngine.dll` khi chạy Play Mode, hãy thử trực tiếp trên điện thoại Android.

![Ảnh đánh dấu dùng để hiển thị quả địa cầu](Assets/Editor/Vuforia/ImageTargetTextures/ar_project/marker_scaled.jpg)
