# Hệ Thống Đặt Chuyến Xe Và Phân Phối Tài Xế (RideBookingSystem)

Đồ án học phần **Phát triển ứng dụng phân tán** — xây dựng trên nền tảng **.NET 10 (C#)**, **PostgreSQL**, **RabbitMQ** và **ASP.NET Core SignalR**, đóng gói hoàn chỉnh bằng **Docker & Docker Compose**.

---

## 1. Kiến trúc tổng thể & Luồng sự kiện

```mermaid
flowchart LR
    Client["RideBooking.PassengerClient\n(Console App)"]
    Api["RideBooking.TripApi\n(Minimal API :5027 -> :8080)"]
    DB[("PostgreSQL 17\n(trips, drivers)")]
    MQ[["RabbitMQ 3\nExchange: ridebooking.events"]]
    Worker["RideBooking.MatchingWorker\n(Worker Service)"]
    Notify["RideBooking.NotificationService\n(SignalR Hub :5010 -> :8080)"]

    Client -- "REST HTTP\n(POST/GET/PATCH /trips, /drivers)" --> Api
    Api -- "EF Core Read/Write" --> DB
    Api -- "Publish TripRequestedEvent\n& TripStatusChangedEvent" --> MQ
    MQ -- "Queue: ridebooking.trip.requested" --> Worker
    Worker -- "EF Core Transaction\n(Assign Driver & Matched)" --> DB
    Worker -- "Publish TripStatusChangedEvent" --> MQ
    MQ -- "Queue: ridebooking.trip.status-changed" --> Notify
    Notify == "SignalR Realtime (/hubs/trips)\nTripStatusChanged" ==> Client
```

### Cấu trúc Solution
| Project | Loại ứng dụng | Vai trò chính |
|---|---|---|
| `RideBooking.Contracts` | Class Library | Định nghĩa enum `TripStatus`, các DTO (`TripDto`, `DriverDto`, `CreateTripRequest`, `UpdateTripStatusRequest`), sự kiện (`TripRequestedEvent`, `TripStatusChangedEvent`) và cấu hình `RabbitMqOptions`. |
| `RideBooking.TripApi` | ASP.NET Core Minimal API | Quản lý dữ liệu chuyến xe & tài xế trên PostgreSQL qua EF Core (tự động tạo schema & seed 5 tài xế mẫu), cung cấp REST API và phát sự kiện lên RabbitMQ. |
| `RideBooking.MatchingWorker` | .NET Worker Service | Lắng nghe `TripRequestedEvent` từ RabbitMQ, tìm tài xế khả dụng đầu tiên, cập nhật chuyến sang `Matched` (hoặc bỏ qua nếu đã `Cancelled`), đánh dấu tài xế bận và phát `TripStatusChangedEvent`. |
| `RideBooking.NotificationService` | ASP.NET Core + SignalR | Lắng nghe `TripStatusChangedEvent` từ RabbitMQ và đẩy thông báo realtime qua SignalR Hub `/hubs/trips` theo nhóm người dùng (`user:{userId}`) và nhóm chuyến (`trip:{tripId}`). |
| `RideBooking.PassengerClient` | Console App | Ứng dụng dòng lệnh cho hành khách: kết nối SignalR nhận thông báo realtime trên màn hình và cung cấp menu gọi đầy đủ các REST API. |

---

## 2. Yêu cầu môi trường

- **Docker Desktop** (chế độ Linux containers) có tích hợp `docker compose`.
- **.NET 10 SDK** (để chạy ứng dụng tương tác `RideBooking.PassengerClient` trên máy host hoặc chạy local khi phát triển).

---

## 3. Cấu hình & Biến môi trường

Toàn bộ chuỗi kết nối DB, thông tin RabbitMQ và URL dịch vụ đều được tách ra `appsettings.json` / biến môi trường (không hardcode trong mã nguồn):

| Service | Biến môi trường chính | Giá trị mặc định trong Docker Compose |
|---|---|---|
| `postgres` | `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD` | `ridebooking_db`, `postgres`, `postgres` |
| `rabbitmq` | `RABBITMQ_DEFAULT_USER`, `RABBITMQ_DEFAULT_PASS` | `guest`, `guest` |
| `trip-api` | `ConnectionStrings__DefaultConnection`<br>`RabbitMq__HostName`, `RabbitMq__Port` | `Host=postgres;Port=5432;Database=ridebooking_db;...`<br>`rabbitmq`, `5672` |
| `matching-worker` | `ConnectionStrings__DefaultConnection`<br>`RabbitMq__HostName`, `RabbitMq__Port` | `Host=postgres;Port=5432;Database=ridebooking_db;...`<br>`rabbitmq`, `5672` |
| `notification-service` | `RabbitMq__HostName`, `RabbitMq__Port` | `rabbitmq`, `5672` |
| `PassengerClient` | `TRIP_API_URL` (hoặc `ServiceUrls__TripApi`)<br>`NOTIFICATION_SERVICE_URL` (hoặc `ServiceUrls__NotificationService`) | `http://localhost:5027`<br>`http://localhost:5010` |

> Bạn có thể sao chép `.env.example` thành `.env` tại thư mục gốc nếu muốn thay đổi cổng host hoặc mật khẩu mặc định.

### Bảng cổng (Port Mapping) ra máy Host
- **Web Frontend (Demo UI)**: `http://localhost:3000` (map vào cổng `80` của container `web-frontend`)
- **Trip API**: `http://localhost:5027` (map vào cổng `8080` của container `trip-api`)
- **Notification Service (SignalR Hub)**: `http://localhost:5010/hubs/trips` (map vào cổng `8080` của container `notification-service`)
- **RabbitMQ Management UI**: `http://localhost:15672` (đăng nhập `guest` / `guest`)
- **PostgreSQL**: `localhost:5432`

---

## 4. Hướng dẫn khởi chạy hệ thống bằng Docker Compose

### Bước 1: Build và khởi động toàn bộ hạ tầng + backend services
Mở terminal tại thư mục gốc `RideBookingSystem` và chạy:

```powershell
docker compose up --build -d
```

Docker Compose sẽ tự động thực hiện theo đúng thứ tự phụ thuộc:
1. Khởi chạy `postgres` và `rabbitmq`, thực hiện `healthcheck` liên tục.
2. Chỉ khi `postgres` và `rabbitmq` đạt trạng thái **`healthy`**, các container `trip-api`, `matching-worker` và `notification-service` mới được khởi chạy trên cùng mạng nội bộ `ridebooking-net` và giao tiếp với nhau qua service name (`postgres`, `rabbitmq`).
3. `trip-api` tự động khởi tạo bảng `trips`, `drivers` và **seed sẵn 5 tài xế khả dụng**.

### Bước 2: Kiểm tra trạng thái các container và log
```powershell
# Kiểm tra danh sách container đang chạy và trạng thái healthy
docker compose ps

# Theo dõi log realtime của cả 3 service .NET
docker compose logs -f trip-api matching-worker notification-service
```

Kiểm tra nhanh health endpoint trên trình duyệt hoặc terminal:
- `http://localhost:3000/` -> giao diện Web Frontend Demo (đặt xe, theo dõi SignalR realtime, tra cứu tài xế & lịch sử)
- `http://localhost:5027/` -> thông tin trạng thái `RideBooking.TripApi`
- `http://localhost:5027/drivers/available` -> danh sách 5 tài xế khả dụng
- `http://localhost:5010/` -> thông tin trạng thái `RideBooking.NotificationService`
- `http://localhost:15672/` -> giao diện quản trị RabbitMQ (kiểm tra Exchange `ridebooking.events` và 2 Queue `ridebooking.trip.requested`, `ridebooking.trip.status-changed`)

---

## 5. Hướng dẫn chạy `RideBooking.PassengerClient` để Demo

Mở một cửa sổ terminal mới trên máy host tại thư mục gốc `RideBookingSystem` và chạy:

```powershell
dotnet run --project RideBooking.PassengerClient
```

*(Nếu bạn đổi cổng trong `.env`, có thể truyền biến môi trường trước khi chạy, ví dụ: `$env:TRIP_API_URL="http://localhost:5027"; $env:NOTIFICATION_SERVICE_URL="http://localhost:5010"`).*

### Kịch bản Demo chuẩn trên Console Menu
1. **Đăng nhập hành khách**: Nhấn `Enter` để dùng mã mặc định `user-01` (`Nguyễn Văn Khách`) hoặc nhập mã tùy ý. Ngay lập tức client sẽ báo:
   `[SignalR] Đã kết nối tới http://localhost:5010/hubs/trips (User group: 'user:user-01')`.
2. **Xem tài xế khả dụng (Phím `5`)**: Gọi `GET /drivers/available` — hiển thị 5 tài xế đang rảnh (`Available: True`).
3. **Đặt chuyến xe mới (Phím `1`)**:
   - Nhập điểm đón & điểm đến (hoặc nhấn `Enter` để dùng địa điểm mẫu).
   - `TripApi` lưu chuyến với trạng thái `Requested` và gửi `TripRequestedEvent` lên RabbitMQ.
   - Chỉ sau tích tắc, `MatchingWorker` xử lý sự kiện, gán tài xế đầu tiên và gửi `TripStatusChangedEvent`.
   - Màn hình `PassengerClient` tự động bật khung thông báo realtime:
     `[SIGNALR REALTIME NOTIFICATION] Trạng thái: Requested ==> Matched` kèm họ tên, số điện thoại và biển số xe của tài xế!
4. **Tra cứu chi tiết chuyến (Phím `2`)**: Nhấn `Enter` để tra cứu ngay mã chuyến vừa tạo (`GET /trips/{id}`), xác nhận thông tin tài xế đã lưu trong PostgreSQL.
5. **Kiểm tra lại danh sách tài xế rảnh (Phím `5`)**: Số tài xế khả dụng giảm từ `5` xuống `4` (tài xế vừa nhận chuyến đã chuyển sang bận).
6. **Cập nhật trạng thái hành trình (Phím `4`)**:
   - Chọn trạng thái `3` (`InProgress`) -> nhận ngay thông báo SignalR `Matched ==> InProgress`.
   - Chọn tiếp trạng thái `4` (`Completed`) -> nhận ngay thông báo SignalR `InProgress ==> Completed`. Đồng thời tài xế được **tự động giải phóng** trở lại danh sách khả dụng (bấm phím `5` sẽ thấy đủ `5` tài xế rảnh).
7. **Xem lịch sử chuyến của hành khách (Phím `3`)**: Gọi `GET /users/user-01/trips` để xem toàn bộ danh sách chuyến đã đặt.

---

## 6. Kiểm tra khả năng chịu lỗi & phục hồi (Fault Tolerance / Resilience)

Hệ thống sử dụng **Durable Exchange & Durable Queues** kết hợp **Persistent Messages**, **Manual Ack/Nack** và **vòng lặp Retry/Reconnect tự động**, đảm bảo không mất dữ liệu khi một thành phần tạm thời gián đoạn.

### Kịch bản A: Dừng tạm thời `matching-worker` (Xử lý bất đồng bộ qua hàng đợi bền vững)
1. Dừng container phân phối tài xế:
   ```powershell
   docker compose stop matching-worker
   ```
2. Trên `PassengerClient`, bấm phím **`1`** để tạo 1 hoặc 2 chuyến xe mới.
   - `TripApi` vẫn hoạt động bình thường, trả về chuyến ở trạng thái `Requested`.
   - Mở RabbitMQ UI (`http://localhost:15672` -> tab **Queues**), bạn sẽ thấy các message nằm chờ an toàn trong queue `ridebooking.trip.requested` (`Ready: 1+`).
3. Khởi động lại `matching-worker`:
   ```powershell
   docker compose start matching-worker
   ```
4. **Kết quả quan sát**: Ngay khi `matching-worker` khởi động lên, nó tự động tiêu thụ toàn bộ các yêu cầu đang chờ trong queue, gán tài xế trong DB và đẩy sự kiện sang `notification-service`. Màn hình `PassengerClient` lập tức nhận đủ các thông báo SignalR `Requested ==> Matched` mà không bị mất chuyến nào!

### Kịch bản B: Hành khách hủy chuyến (`Cancelled`) trước khi Worker xử lý
1. Dừng tạm thời `matching-worker`:
   ```powershell
   docker compose stop matching-worker
   ```
2. Trên `PassengerClient`, bấm phím **`1`** tạo chuyến xe mới, sau đó bấm ngay phím **`4`** đổi trạng thái chuyến vừa tạo sang **`5` (`Cancelled`)**.
3. Bật lại `matching-worker`:
   ```powershell
   docker compose start matching-worker
   ```
4. **Kết quả quan sát**: Xem log `docker compose logs matching-worker` sẽ thấy thông báo:
   `Trip <id> has already been Cancelled. Keeping status Cancelled and skipping driver assignment.`
   Chuyến xe vẫn giữ nguyên trạng thái `Cancelled` và không làm tốn tài xế khả dụng.

### Kịch bản C: Dừng tạm thời `notification-service` (SignalR Auto-Reconnect & Bảo toàn thông báo)
1. Trong lúc `PassengerClient` đang mở, dừng dịch vụ thông báo:
   ```powershell
   docker compose stop notification-service
   ```
   - Màn hình `PassengerClient` hiển thị cảnh báo màu vàng: `[SignalR] Mất kết nối... Đang tự động kết nối lại...`.
2. Bấm phím **`1`** trên `PassengerClient` để đặt chuyến mới.
   - `TripApi` và `MatchingWorker` vẫn khớp tài xế thành công (`Matched` trong DB), đồng thời `TripStatusChangedEvent` được lưu bền vững trong queue `ridebooking.trip.status-changed`.
3. Khởi động lại `notification-service`:
   ```powershell
   docker compose start notification-service
   ```
4. **Kết quả quan sát**: `PassengerClient` tự động báo `[SignalR] Đã kết nối lại thành công!` và đăng ký lại vào group người dùng/chuyến xe; `notification-service` đọc queue và phát thông báo realtime tới client.

### Kịch bản D: Khởi động lại `rabbitmq` (Tự phục hồi kết nối Broker)
```powershell
docker compose restart rabbitmq
docker compose logs -f matching-worker notification-service
```
- Khi RabbitMQ tắt, cả `matching-worker` và `notification-service` phát hiện sự kiện `ConnectionShutdown`, ghi log cảnh báo và tự động chờ/thử kết nối lại theo chu kỳ backoff mà **không bị crash container**, tiếp tục lắng nghe queue ngay khi RabbitMQ hoạt động trở lại.

---

## 7. Dừng và dọn dẹp hệ thống

```powershell
# Dừng các container (giữ lại dữ liệu PostgreSQL và RabbitMQ trong volume)
docker compose down

# Dừng và xóa sạch cả dữ liệu volume để reset từ đầu
docker compose down -v
```
