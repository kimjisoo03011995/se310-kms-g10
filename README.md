# SE310 KMS · Nhóm G10 · UIT

Hệ thống quản lý trường mầm non cho trẻ từ 18 tháng đến 6 tuổi. Một ứng dụng web phục vụ nghiệp vụ nhà trường trên desktop và thao tác của phụ huynh, người đón hộ trên điện thoại.

Kho mã khởi tạo gồm một ứng dụng ASP.NET Core có endpoint kiểm tra hoạt động, bản kế hoạch cho bốn thành viên và mã demo seminar. Tiến độ nghiệp vụ được theo dõi theo các tiêu chí nghiệm thu trong kế hoạch.

## Bắt đầu

Cài [.NET SDK 10](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), rồi chạy từ thư mục gốc:

```powershell
dotnet run --project src/Kms.Web --urls http://localhost:5080
```

Mở [trang chủ KMS](http://localhost:5080) hoặc [endpoint kiểm tra hoạt động](http://localhost:5080/health). Để demo bằng tài khoản và dữ liệu mẫu, xem hướng dẫn khởi tạo bên dưới.

- [Phân công, mốc tích hợp và nghiệm thu](docs/ke-hoach.md)
- [Kiến trúc, công nghệ, dữ liệu và quy tắc nghiệp vụ](docs/kien-truc.md)
- [ERD, ma trận quyền và đối chiếu use case](docs/erd-quyen-nghiep-vu.md)
- [Schema MySQL, migration và thiết lập dev database](docs/co-so-du-lieu.md)
- [Khởi tạo dữ liệu mẫu và tài khoản demo](docs/van-hanh-kms.md#dữ-liệu-demo-dùng-chung)
- [Thiết kế luồng camera nội bộ và adapter NVR](docs/camera-nvr.md)
- [Thiết kế trợ lý quy trình KMS dùng ME.AI và MAF](docs/tro-ly-kms.md)
- [Demo seminar và thiết kế trợ lý KMS](docs/seminar-ai.md)

## Làm việc theo nhóm

Mỗi hạng mục trong kế hoạch có một người phụ trách và một người review. Tạo branch từ `main`, đặt tên theo nghiệp vụ, ví dụ `feature/pickup`, rồi mở pull request kèm mã use case và kết quả kiểm thử. Người phụ trách migration của mỗi hạng mục phối hợp với trưởng nhóm khi thay đổi schema dùng chung.

Dùng dữ liệu tổng hợp khi seed và quay demo. Để API key, mật khẩu và chuỗi kết nối trong biến môi trường hoặc .NET User Secrets. Ảnh, hồ sơ và clip dùng cho nghiệp vụ lưu ngoài cây mã nguồn.
