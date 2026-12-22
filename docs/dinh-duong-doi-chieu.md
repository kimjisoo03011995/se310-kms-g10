# Đối chiếu phép tính tay Dinh dưỡng & Thực đơn theo khối (Issue #13)

Tài liệu đối chiếu phép tính tay với kết quả trả về từ `MenuPlanningService` và API `GET /api/care/nutrition/menus/{id}` trên bộ dữ liệu mẫu nạp bởi [SchoolDemoSeed.cs](../src/Kms.Web/School/SchoolDemoSeed.cs) và kiểm thử tự động trong [tests/Kms.Care.Smoke](../tests/Kms.Care.Smoke/Program.cs).

## 1. Công thức chuẩn và danh mục 12 nguyên liệu mẫu

- **Thành phần theo định lượng từng nguyên liệu** (`GramsPerChild`, đơn vị gram):
  - `Kcal = EnergyKcalPer100G × (GramsPerChild / 100)`
  - `P (g) = ProteinGramsPer100G × (GramsPerChild / 100)`
  - `L (g) = FatGramsPer100G × (GramsPerChild / 100)`
  - `G (g) = CarbohydrateGramsPer100G × (GramsPerChild / 100)`
- **Tỷ lệ % năng lượng P : L : G** (hệ số chuẩn Atwater: `4 kcal/g Protein`, `9 kcal/g Lipid`, `4 kcal/g Glucid`):
  - `MacroKcal = 4 × ΣP + 9 × ΣL + 4 × ΣG`
  - `%P = (4 × ΣP / MacroKcal) × 100`, `%L = (9 × ΣL / MacroKcal) × 100`, `%G = (4 × ΣG / MacroKcal) × 100` (làm tròn 2 chữ số thập phân; nếu `MacroKcal = 0` thì cả 3 tỷ lệ = `0%`).
- **Quy tắc so sánh định mức khối (`NutritionTarget`)**:
  - `Actual < Min` → `BelowMin` (**Thiếu**)
  - `Actual > Max` → `AboveMax` (**Vượt định mức**)
  - `Min <= Actual <= Max` → `InRange` (**Đạt định mức**)

| # | Nguyên liệu | Kcal / 100g | Đạm · P (g) | Béo · L (g) | Bột đường · G (g) | Tồn kho đầu kỳ (g) | Lưu ý dị ứng mẫu |
|---:|---|---:|---:|---:|---:|---:|---|
| 1 | Gạo tẻ | 350.0 | 8.0 | 1.0 | 77.0 | 20,000 | — |
| 2 | Thịt thăn heo | 143.0 | 21.0 | 6.5 | 0.0 | 8,000 | — |
| 3 | Thịt ức gà | 165.0 | 23.0 | 8.0 | 0.0 | 6,000 | — |
| 4 | Tôm biển tươi | 90.0 | 19.0 | 1.5 | 0.0 | 3,000 | Khớp `Tôm biển` (Bé An · Mầm A) |
| 5 | Trứng gà | 155.0 | 13.0 | 11.0 | 1.0 | 4,000 | — |
| 6 | Sữa bò tươi | 62.0 | 3.2 | 3.5 | 4.5 | 12,000 | Khớp `Sữa bò` (Bé Bình · Lá B) |
| 7 | Dầu ăn thực vật | 900.0 | 0.0 | 100.0 | 0.0 | 4,000 | — |
| 8 | Dầu đậu phộng | 884.0 | 0.0 | 98.0 | 0.0 | 1,500 | Khớp `Đậu phộng` (Bé An · Mầm A) |
| 9 | Bí đỏ | 26.0 | 1.0 | 0.1 | 5.5 | 5,000 | — |
| 10 | Cà rốt | 41.0 | 1.0 | 0.2 | 8.8 | 4,000 | — |
| 11 | Rau cải ngọt | 18.0 | 2.0 | 0.2 | 2.0 | 4,000 | — |
| 12 | Chuối chín | 89.0 | 1.1 | 0.3 | 20.5 | 5,000 | — |

## 2. Định mức dinh dưỡng theo 5 khối tuổi (`nutrition_targets`)

| Mã khối | Tên khối | Độ tuổi | Năng lượng (Kcal/ngày) | Đạm (% P) | Béo (% L) | Bột đường (% G) |
|---|---|---|---:|---:|---:|---:|
| `GNHATRE` | Nhà trẻ bé Demo | 18–23 tháng | 550 – 650 | 13 – 20% | 30 – 40% | 45 – 55% |
| `GNHO` | Nhà trẻ lớn Demo | 24–35 tháng | 600 – 700 | 13 – 20% | 30 – 40% | 45 – 55% |
| `GMAM` | Mầm Demo | 36–47 tháng | 615 – 726 | 13 – 20% | 25 – 35% | 50 – 60% |
| `GCHOI` | Chồi Demo | 48–59 tháng | 650 – 760 | 13 – 20% | 25 – 35% | 50 – 60% |
| `GLA` | Lá Demo | 60–72 tháng | 680 – 800 | 13 – 20% | 25 – 35% | 50 – 60% |

---

## 3. Đối chiếu phép tính tay chi tiết cho từng khối tuổi

### 3.1. Khối Nhà trẻ bé (`GNHATRE` · 18–23 tháng)
Định mức: **550–650 kcal · P 13–20% · L 30–40% · G 45–55%**

#### Thứ 2 — Ngày đạt định mức (`InRange` 4/4)

| Bữa & Món | Nguyên liệu | Gram/trẻ | Kcal | P (g) | L (g) | G (g) |
|---|---|---:|---:|---:|---:|---:|
| Sáng · Cháo thịt heo bí đỏ | Gạo tẻ | 40 | 140.00 | 3.20 | 0.40 | 30.80 |
| | Thịt thăn heo | 35 | 50.05 | 7.35 | 2.275 | 0.00 |
| | Bí đỏ | 30 | 7.80 | 0.30 | 0.03 | 1.65 |
| | Dầu ăn thực vật | 8 | 72.00 | 0.00 | 8.00 | 0.00 |
| Trưa · Cháo ức gà cà rốt | Gạo tẻ | 45 | 157.50 | 3.60 | 0.45 | 34.65 |
| | Thịt ức gà | 35 | 57.75 | 8.05 | 2.80 | 0.00 |
| | Cà rốt | 30 | 12.30 | 0.30 | 0.06 | 2.64 |
| | Dầu ăn thực vật | 8 | 72.00 | 0.00 | 8.00 | 0.00 |
| Xế · Sữa tươi & chuối nghiền | Sữa bò tươi | 80 | 49.60 | 2.56 | 2.80 | 3.60 |
| | Chuối chín | 30 | 26.70 | 0.33 | 0.09 | 6.15 |
| **Tổng Thứ 2** | | | **645.70** | **25.69** | **24.91** *(24.905)* | **79.49** |

- `MacroKcal = 25.69 × 4 + 24.905 × 9 + 79.49 × 4 = 102.76 + 224.145 + 317.96 = 644.865 kcal`
- **Tỷ lệ tính tay**: `%P = 15.94%`, `%L = 34.76%`, `%G = 49.31%` → **Khớp API (sai số 0.00)**.
- **So sánh định mức**: Kcal `645.70` (`InRange`), `%P = 15.94%` (`InRange`), `%L = 34.76%` (`InRange`), `%G = 49.31%` (`InRange`).

#### Thứ 3 — Ngày ngoài định mức (`BelowMin` / `AboveMax`)
- Món: Sáng `Gạo tẻ 45g + Bí đỏ 30g`; Trưa `Gạo tẻ 45g + Tôm biển tươi 25g + Rau cải ngọt 25g`; Xế `Chuối chín 60g`.
- Tổng: `Kcal = 403.20` (`BelowMin < 550`), `P = 13.41g (13.33% · InRange)`, `L = 1.54g (3.43% · BelowMin < 30%)`, `G = 83.75g (83.24% · AboveMax > 55%)`.

---

### 3.2. Khối Nhà trẻ lớn (`GNHO` · 24–35 tháng)
Định mức: **600–700 kcal · P 13–20% · L 30–40% · G 45–55%**

#### Thứ 2 — Ngày đạt định mức (`InRange` 4/4)

| Bữa & Món | Nguyên liệu | Gram/trẻ | Kcal | P (g) | L (g) | G (g) |
|---|---|---:|---:|---:|---:|---:|
| Sáng · Cháo thịt heo cà rốt | Gạo tẻ | 45 | 157.50 | 3.60 | 0.45 | 34.65 |
| | Thịt thăn heo | 35 | 50.05 | 7.35 | 2.275 | 0.00 |
| | Cà rốt | 30 | 12.30 | 0.30 | 0.06 | 2.64 |
| | Dầu ăn thực vật | 8 | 72.00 | 0.00 | 8.00 | 0.00 |
| Trưa · Cơm nát ức gà bí đỏ | Gạo tẻ | 45 | 157.50 | 3.60 | 0.45 | 34.65 |
| | Thịt ức gà | 40 | 66.00 | 9.20 | 3.20 | 0.00 |
| | Bí đỏ | 35 | 9.10 | 0.35 | 0.035 | 1.925 |
| | Dầu ăn thực vật | 8 | 72.00 | 0.00 | 8.00 | 0.00 |
| Xế · Sữa tươi & chuối chín | Sữa bò tươi | 100 | 62.00 | 3.20 | 3.50 | 4.50 |
| | Chuối chín | 30 | 26.70 | 0.33 | 0.09 | 6.15 |
| **Tổng Thứ 2** | | | **685.15** | **27.93** | **26.06** | **84.52** *(84.515)* |

- `MacroKcal = 27.93 × 4 + 26.06 × 9 + 84.515 × 4 = 111.72 + 234.54 + 338.06 = 684.32 kcal`
- **Tỷ lệ tính tay**: `%P = 16.33%`, `%L = 34.27%`, `%G = 49.40%` → **Khớp API (sai số 0.00)**.
- **So sánh định mức**: 4/4 `InRange`.

#### Thứ 3 — Ngày ngoài định mức
- Món: Sáng `Gạo tẻ 45g + Trứng gà 30g + Rau cải ngọt 30g`; Trưa `Gạo tẻ 45g + Tôm biển tươi 30g + Bí đỏ 30g`; Xế `Chuối chín 60g`.
- Tổng: `Kcal = 455.10` (`BelowMin < 600`), `P = 18.36g (16.16% · InRange)`, `L = 4.92g (9.75% · BelowMin < 30%)`, `G = 84.15g (74.09% · AboveMax > 55%)`.

---

### 3.3. Khối Mầm (`GMAM` · 36–47 tháng — Có Bé An Demo dị ứng `Đậu phộng` & `Tôm biển`)
Định mức: **615–726 kcal · P 13–20% · L 25–35% · G 50–60%**

#### Thứ 2 — Ngày đạt định mức (`InRange` 4/4)

| Bữa & Món | Nguyên liệu | Gram/trẻ | Kcal | P (g) | L (g) | G (g) |
|---|---|---:|---:|---:|---:|---:|
| Sáng · Cháo thịt heo rau cải | Gạo tẻ | 45 | 157.50 | 3.60 | 0.45 | 34.65 |
| | Thịt thăn heo | 35 | 50.05 | 7.35 | 2.275 | 0.00 |
| | Rau cải ngọt | 30 | 5.40 | 0.60 | 0.06 | 0.60 |
| | Dầu ăn thực vật | 6 | 54.00 | 0.00 | 6.00 | 0.00 |
| Trưa · Cơm ức gà kho cà rốt | Gạo tẻ | 55 | 192.50 | 4.40 | 0.55 | 42.35 |
| | Thịt ức gà | 40 | 66.00 | 9.20 | 3.20 | 0.00 |
| | Cà rốt | 35 | 14.35 | 0.35 | 0.07 | 3.08 |
| | Dầu ăn thực vật | 6 | 54.00 | 0.00 | 6.00 | 0.00 |
| Xế · Sữa tươi & chuối chín | Sữa bò tươi | 100 | 62.00 | 3.20 | 3.50 | 4.50 |
| | Chuối chín | 40 | 35.60 | 0.44 | 0.12 | 8.20 |
| **Tổng Thứ 2** | | | **691.40** | **29.14** | **22.23** *(22.225)* | **93.38** |

- `MacroKcal = 29.14 × 4 + 22.225 × 9 + 93.38 × 4 = 116.56 + 200.025 + 373.52 = 690.105 kcal`
- **Tỷ lệ tính tay**: `%P = 16.89%`, `%L = 28.98%`, `%G = 54.13%` → **Khớp API (sai số 0.00)**.
- **So sánh định mức**: 4/4 `InRange`.

#### Thứ 3 — Ngày ngoài định mức (`AboveMax` Kcal & `%L`) + Kích hoạt dị ứng Bé An
- Món:
  - Sáng · *Cháo tôm biển dầu đậu phộng*: `Gạo tẻ 55g` + `Tôm biển tươi 40g` + `Dầu đậu phộng 15g`
  - Trưa · *Cơm trứng chiên dầu đậu phộng & canh bí đỏ*: `Gạo tẻ 65g` + `Trứng gà 60g` + `Bí đỏ 40g` + `Dầu đậu phộng 18g`
  - Xế · *Sữa tươi & chuối chín*: `Sữa bò tươi 120g` + `Chuối chín 50g`
- Tổng: `Kcal = 970.02` (`AboveMax > 726`), `P = 29.79g` (`12.30% · BelowMin < 13%`), `L = 45.13g` (`41.93% · AboveMax > 35%`), `G = 110.85g` (`45.77% · BelowMin < 50%`), `MacroKcal = 968.73 kcal`.
- **Cảnh báo dị ứng**: kích hoạt đồng thời cả `Tôm biển` (khớp `Tôm biển tươi`) và `Đậu phộng` (khớp `Dầu đậu phộng`) cho **Bé An Demo (Lớp Mầm A)**.

---

### 3.4. Khối Chồi (`GCHOI` · 48–59 tháng)
Định mức: **650–760 kcal · P 13–20% · L 25–35% · G 50–60%**

#### Thứ 2 — Ngày đạt định mức (`InRange` 4/4)

| Bữa & Món | Nguyên liệu | Gram/trẻ | Kcal | P (g) | L (g) | G (g) |
|---|---|---:|---:|---:|---:|---:|
| Sáng · Cháo thịt heo bí đỏ | Gạo tẻ | 50 | 175.00 | 4.00 | 0.50 | 38.50 |
| | Thịt thăn heo | 35 | 50.05 | 7.35 | 2.275 | 0.00 |
| | Bí đỏ | 35 | 9.10 | 0.35 | 0.035 | 1.925 |
| | Dầu ăn thực vật | 6 | 54.00 | 0.00 | 6.00 | 0.00 |
| Trưa · Cơm ức gà kho cà rốt | Gạo tẻ | 60 | 210.00 | 4.80 | 0.60 | 46.20 |
| | Thịt ức gà | 45 | 74.25 | 10.35 | 3.60 | 0.00 |
| | Cà rốt | 35 | 14.35 | 0.35 | 0.07 | 3.08 |
| | Dầu ăn thực vật | 6 | 54.00 | 0.00 | 6.00 | 0.00 |
| Xế · Sữa tươi & chuối chín | Sữa bò tươi | 100 | 62.00 | 3.20 | 3.50 | 4.50 |
| | Chuối chín | 45 | 40.05 | 0.495 | 0.135 | 9.225 |
| **Tổng Thứ 2** | | | **742.80** | **30.90** *(30.895)* | **22.72** *(22.715)* | **103.43** |

- `MacroKcal = 30.895 × 4 + 22.715 × 9 + 103.43 × 4 = 123.58 + 204.435 + 413.72 = 741.735 kcal`
- **Tỷ lệ tính tay**: `%P = 16.66%`, `%L = 27.56%`, `%G = 55.78%` → **Khớp API (sai số 0.00)**.
- **So sánh định mức**: 4/4 `InRange`.

#### Thứ 3 — Ngày ngoài định mức
- Món: Sáng `Gạo tẻ 45g + Thịt thăn heo 30g + Rau cải ngọt 30g`; Trưa `Gạo tẻ 55g + Tôm biển tươi 35g + Bí đỏ 35g`; Xế `Chuối chín 60g`.
- Tổng: `Kcal = 492.30` (`BelowMin < 650`), `P = 22.56g (18.37% · InRange)`, `L = 3.75g (6.87% · BelowMin < 25%)`, `G = 91.83g (74.76% · AboveMax > 60%)`.

---

### 3.5. Khối Lá (`GLA` · 60–72 tháng — Có Bé Bình Demo dị ứng `Sữa bò`)
Định mức: **680–800 kcal · P 13–20% · L 25–35% · G 50–60%**

#### Thứ 2 — Ngày đạt định mức (`InRange` 4/4)

| Bữa & Món | Nguyên liệu | Gram/trẻ | Kcal | P (g) | L (g) | G (g) |
|---|---|---:|---:|---:|---:|---:|
| Sáng · Cháo thịt heo bí đỏ | Gạo tẻ | 50 | 175.00 | 4.00 | 0.50 | 38.50 |
| | Thịt thăn heo | 40 | 57.20 | 8.40 | 2.60 | 0.00 |
| | Bí đỏ | 40 | 10.40 | 0.40 | 0.04 | 2.20 |
| | Dầu ăn thực vật | 7 | 63.00 | 0.00 | 7.00 | 0.00 |
| Trưa · Cơm ức gà cà rốt & canh rau cải | Gạo tẻ | 60 | 210.00 | 4.80 | 0.60 | 46.20 |
| | Thịt ức gà | 45 | 74.25 | 10.35 | 3.60 | 0.00 |
| | Cà rốt | 40 | 16.40 | 0.40 | 0.08 | 3.52 |
| | Rau cải ngọt | 30 | 5.40 | 0.60 | 0.06 | 0.60 |
| | Dầu ăn thực vật | 7 | 63.00 | 0.00 | 7.00 | 0.00 |
| Xế · Trứng gà luộc & chuối chín | Trứng gà | 40 | 62.00 | 5.20 | 4.40 | 0.40 |
| | Chuối chín | 60 | 53.40 | 0.66 | 0.18 | 12.30 |
| **Tổng Thứ 2** | | | **790.05** | **34.81** | **26.06** | **103.72** |

- `MacroKcal = 34.81 × 4 + 26.06 × 9 + 103.72 × 4 = 139.24 + 234.54 + 414.88 = 788.66 kcal`
- **Tỷ lệ tính tay**: `%P = 17.66%`, `%L = 29.74%`, `%G = 52.61%` → **Khớp API (sai số 0.00)**.
- **So sánh định mức**: 4/4 `InRange`.

#### Thứ 3 — Ngày ngoài định mức (`AboveMax` Kcal & `%L`) + Kích hoạt dị ứng Bé Bình
- Món:
  - Sáng · *Cháo trứng sữa bò tươi*: `Gạo tẻ 55g` + `Trứng gà 55g` + `Sữa bò tươi 150g` + `Dầu ăn thực vật 12g`
  - Trưa · *Cơm thịt heo chiên & canh cà rốt*: `Gạo tẻ 70g` + `Thịt thăn heo 60g` + `Cà rốt 40g` + `Dầu ăn thực vật 15g`
  - Xế · *Sữa bò tươi & chuối chín*: `Sữa bò tươi 150g` + `Chuối chín 60g`
- Tổng: `Kcal = 1107.35` (`AboveMax > 800`), `P = 40.41g` (`14.60% · InRange`), `L = 48.96g` (`39.81% · AboveMax > 35%`), `G = 126.12g` (`45.58% · BelowMin < 50%`), `MacroKcal = 1106.76 kcal`.
- **Cảnh báo dị ứng**: kích hoạt `Sữa bò` (khớp `Sữa bò tươi` ở cả Bữa sáng và Bữa xế) cho **Bé Bình Demo (Lớp Lá B)**.

---

## 4. Bảng tổng hợp đối chiếu kết quả tính tay vs API

| Khối | Ngày | Kcal (Tay / API) | %P (Tay / API) | %L (Tay / API) | %G (Tay / API) | Kết quả định mức | Sai số |
|---|---|---:|---:|---:|---:|---|---:|
| `GNHATRE` | Thứ 2 | 645.70 / 645.70 | 15.94% / 15.94% | 34.76% / 34.76% | 49.31% / 49.31% | 4/4 `InRange` | 0.00 |
| `GNHATRE` | Thứ 3 | 403.20 / 403.20 | 13.33% / 13.33% | 3.43% / 3.43% | 83.24% / 83.24% | Kcal `BelowMin`, %L `BelowMin`, %G `AboveMax` | 0.00 |
| `GNHO` | Thứ 2 | 685.15 / 685.15 | 16.33% / 16.33% | 34.27% / 34.27% | 49.40% / 49.40% | 4/4 `InRange` | 0.00 |
| `GNHO` | Thứ 3 | 455.10 / 455.10 | 16.16% / 16.16% | 9.75% / 9.75% | 74.09% / 74.09% | Kcal `BelowMin`, %L `BelowMin`, %G `AboveMax` | 0.00 |
| `GMAM` | Thứ 2 | 691.40 / 691.40 | 16.89% / 16.89% | 28.98% / 28.98% | 54.13% / 54.13% | 4/4 `InRange` | 0.00 |
| `GMAM` | Thứ 3 | 970.02 / 970.02 | 12.30% / 12.30% | 41.93% / 41.93% | 45.77% / 45.77% | Kcal `AboveMax`, %P `BelowMin`, %L `AboveMax`, %G `BelowMin` | 0.00 |
| `GCHOI` | Thứ 2 | 742.80 / 742.80 | 16.66% / 16.66% | 27.56% / 27.56% | 55.78% / 55.78% | 4/4 `InRange` | 0.00 |
| `GCHOI` | Thứ 3 | 492.30 / 492.30 | 18.37% / 18.37% | 6.87% / 6.87% | 74.76% / 74.76% | Kcal `BelowMin`, %L `BelowMin`, %G `AboveMax` | 0.00 |
| `GLA` | Thứ 2 | 790.05 / 790.05 | 17.66% / 17.66% | 29.74% / 29.74% | 52.61% / 52.61% | 4/4 `InRange` | 0.00 |
| `GLA` | Thứ 3 | 1107.35 / 1107.35 | 14.60% / 14.60% | 39.81% / 39.81% | 45.58% / 45.58% | Kcal `AboveMax`, %L `AboveMax`, %G `BelowMin` | 0.00 |

Tất cả 10 phép tính trên được khẳng định tự động trên MySQL trong [tests/Kms.Care.Smoke/Program.cs](../tests/Kms.Care.Smoke/Program.cs).
