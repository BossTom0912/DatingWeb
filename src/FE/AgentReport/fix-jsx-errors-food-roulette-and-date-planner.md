# Báo Cáo Kỹ Thuật: Sửa Lỗi JSX & Typings Frontend (Food Roulette & Date Planner)

- **Dự án:** DatingWeb / Aura of Intimacy (Frontend)
- **Thư mục:** `D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\FE\aura-of-intimacy`
- **Stack công nghệ:** React 19, TypeScript, Vite, Tailwind CSS
- **Baseline commit:** `d4593de`
- **Thời gian thực hiện:** 17/11/2026

---

## 1. Mục Tiêu & Yêu Cầu

1. **Sửa lỗi P1 tại `src/components/FoodRouletteScreen.tsx` (~ dòng 314):**
   - Ô nhập tên món ăn dùng sai thẻ `<inpu>` thay vì `<input>`.
   - Lỗi khiến state `newFoodName` rỗng, `handleAddNewFood` luôn bị chặn khi submit. Tài khoản mới không thể thêm món đầu tiên để bắt đầu quay thưởng.
   - Yêu cầu: Đổi thành thẻ `<input>` chuẩn, bảo toàn controlled state, validation `required`, placeholder, style Tailwind và xử lý submit form.

2. **Sửa lỗi P2 tại `src/components/DatePlannerScreen.tsx` (~ dòng 265):**
   - Checklist chuẩn bị hẹn hò dùng sai thẻ `<inpu type="checkbox">` thay vì `<input type="checkbox">`.
   - Người dùng không thể tick / bỏ tick hoàn thành mục chuẩn bị và không thể cập nhật thanh tiến độ.
   - Yêu cầu: Khôi phục `<input type="checkbox">` chuẩn HTML, giữ nguyên `checked={item.completed}` và trigger `handleToggleChecklist(item.id)`.

3. **Kiểm tra và nâng cao khả năng phát hiện lỗi JSX với TypeScript:**
   - Dự án thiếu khai báo trực tiếp `@types/react` và `@types/react-dom` trong `package.json`, dẫn đến việc TypeScript không kiểm tra danh sách `JSX.IntrinsicElements` và bỏ lọt lỗi thẻ JSX không hợp lệ.
   - Yêu cầu: Bổ sung typings tương thích React 19 vào `devDependencies`, cập nhật `package-lock.json` bằng npm. Đảm bảo `tsc --noEmit` bắt được tên thẻ sai, tuyệt đối không dùng `any`, `@ts-ignore`, `@ts-nocheck` hoặc khai báo JSX chấp nhận mọi thẻ.

4. **Giới hạn phạm vi & Kiểm chứng:**
   - Chỉ sửa đổi mã nguồn FE tối thiểu cho các lỗi trên.
   - Giữ nguyên giao diện và dữ liệu `localStorage`. Không chèn seed rác vào ứng dụng.
   - Xác minh qua `npm run lint`, `npm run build` và kiểm thử tương tác thực tế tự động trên trình duyệt.

---

## 2. Chi Tiết File Đã Sửa & Nguyên Nhân Từng Lỗi

### 2.1. `src/components/FoodRouletteScreen.tsx` (Lỗi P1)
- **Vị trí sửa:** Dòng 314.
- **Nguyên nhân:** Lỗi đánh máy thẻ JSX `<inpu>` thay vì `<input>`. Do thẻ `<inpu>` không phải là input HTML chuẩn, sự kiện `onChange` và `value` không hoạt động đúng chuẩn biểu mẫu. Người dùng không thể nhập văn bản, khiến biến `newFoodName` luôn là chuỗi rỗng `""`. Khi submit, lệnh `if (!newFoodName.trim()) return;` trong `handleAddNewFood` lập tức dừng thực thi, ngăn cản hoàn toàn việc thêm món ăn mới.
- **Giải pháp:** Thay thế `<inpu` bằng `<input>`, giữ nguyên toàn bộ các props:
  ```tsx
  <input
    type="text"
    required
    placeholder="Tên món ăn (Ví dụ: Gà Rán)"
    value={newFoodName}
    onChange={(e) => setNewFoodName(e.target.value)}
    className="flex-grow bg-white border border-outline-variant rounded-full py-2 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold"
  />
  ```

### 2.2. `src/components/DatePlannerScreen.tsx` (Lỗi P2)
- **Vị trí sửa:** Dòng 265.
- **Nguyên nhân:** Lỗi đánh máy thẻ JSX `<inpu type="checkbox">` thay vì `<input type="checkbox">`. Checkbox không hợp lệ nên không thể nhận tương tác click chuột hoặc phím Space từ người dùng, sự kiện `onChange` không kích hoạt hàm `handleToggleChecklist(item.id)`. Tiến độ chuẩn bị luôn bị đóng băng.
- **Giải pháp:** Khôi phục thẻ `<input>` chuẩn:
  ```tsx
  <input
    type="checkbox"
    checked={item.completed}
    onChange={() => handleToggleChecklist(item.id)}
    className="w-5 h-5 rounded-full border-outline text-primary focus:ring-primary cursor-pointer"
  />
  ```

### 2.3. `package.json` & `package-lock.json` (Lỗi phát hiện JSX)
- **Nguyên nhân:** File `package.json` chỉ phụ thuộc vào `react: ^19.0.1` và `react-dom: ^19.0.1` ở mục `dependencies`, trong khi mục `devDependencies` thiếu `@types/react` và `@types/react-dom`. TypeScript khi không có typings cho React đã không thể map `JSX.IntrinsicElements` với thẻ HTML DOM, khiến `tsc --noEmit` hoàn toàn không cảnh báo khi gặp thẻ lạ như `<inpu>`.
- **Giải pháp:** Cài đặt các gói typings tương thích React 19:
  - `"@types/react": "^19.0.0"`
  - `"@types/react-dom": "^19.0.0"`
  - Đồng bộ cập nhật lockfile `package-lock.json` qua `npm install --save-dev @types/react@^19.0.0 @types/react-dom@^19.0.0`.

---

## 3. Lệnh Kiểm Tra Đã Chạy & Kết Quả

| Lệnh | Mục đích | Kết quả thực tế |
| :--- | :--- | :--- |
| `npm run lint` *(trước khi vá code)* | Xác nhận TypeScript phát hiện được thẻ JSX sai khi đã có typings | **Bắt lỗi chính xác (exit code 1):**<br>• `src/components/DatePlannerScreen.tsx(265,23): error TS2339: Property 'inpu' does not exist on type 'JSX.IntrinsicElements'.`<br>• `src/components/FoodRouletteScreen.tsx(314,19): error TS2339: Property 'inpu' does not exist on type 'JSX.IntrinsicElements'.` |
| `npm run lint` *(sau khi vá code)* | Typecheck toàn bộ dự án sau khi khôi phục `<input>` | **Thành công (exit code 0):** 0 lỗi, toàn bộ codebase tương thích hoàn hảo. |
| `npm run build` | Đóng gói sản phẩm với Vite cho production | **Thành công (exit code 0):** 1680 modules được transform, bundle sinh ra tại `dist/` (`index.html`, CSS 64KB, JS 329KB). |

---

## 4. Kiểm Chứng Tương Tác Thực Tế Trên Trình Duyệt

Quá trình kiểm chứng được tự động hóa qua Chrome DevTools Protocol (CDP) kết nối tới Microsoft Edge Headless với profile tạm thời biệt lập, không đụng chạm dữ liệu người dùng thật.

### Kịch bản 1: Food Roulette (Yêu cầu a & b)
- **Khởi tạo danh sách rỗng:** Truy cập tab Food Roulette khi `foodOptions = []`. Màn hình hiển thị đúng trạng thái rỗng (*"Chưa có món ăn nào"*) và nút *"Quay ngay"* bị vô hiệu hóa (`disabled = true`).
- **Kiểm tra validation tên rỗng / khoảng trắng (b):**
  - Mở drawer thêm món qua nút *"Thêm món"*.
  - Thử submit với tên rỗng `""` và tên chỉ gồm khoảng trắng `"   "`.
  - Kết quả: Không có món ăn nào được tạo, `localStorage.aura_foods` có độ dài 0, nút quay vẫn `disabled`.
- **Thêm món ăn hợp lệ & Quay thưởng (a):**
  - Nhập tên món `"Phở Bò Tái Nạm"`, nhấn *"Lưu món"*.
  - Món ăn được lưu vào state và `localStorage` (số lượng = 1), hiển thị trên giao diện danh sách.
  - Nút *"Quay ngay"* được kích hoạt (`disabled = false`).
  - Kích hoạt quay: Vòng quay xoay với hiệu ứng hoạt họa, sau 4 giây hiển thị Modal kết quả chúc mừng: *"Chốt rồi nhé! - Hôm nay đôi mình sẽ đi ăn món này nha: Phở Bò Tái Nạm"*.
- **Kiểm tra tải lại trang (a):** F5 / reload lại toàn bộ trang web; món `"Phở Bò Tái Nạm"` vẫn được bảo lưu chính xác.

### Kịch bản 2: Date Planner (Yêu cầu c, d & e)
- **Kiểm tra trạng thái không có dữ liệu (e):** Khi `plannerData = null`, màn hình hiển thị chuẩn xác giao diện rỗng: *"Chưa có kế hoạch hẹn hò"* và *"Hai bạn chưa có kế hoạch hẹn hò nào. Hãy cùng tạo một buổi hẹn thật đáng mong chờ nhé!"*.
- **Kiểm tra tương tác Checklist với Fixture (c):**
  - Nạp fixture độc lập gồm 2 mục checklist: `chk-test-1` (*"Mang hoa tươi và thiệp mừng"*) và `chk-test-2` (*"Đặt xe công nghệ khứ hồi"*), ban đầu đều `completed = false`.
  - Tiến độ ban đầu: Hiển thị chính xác **`0%`**.
  - **Tương tác chuột (Mouse click):** Click vào checkbox mục 1 $\rightarrow$ Checkbox được chọn, tiến độ cập nhật lên **`50%`**.
  - **Tương tác bàn phím (Keyboard Space):** Focus vào checkbox mục 2 và kích hoạt phím `Space` $\rightarrow$ Checkbox được chọn, tiến độ cập nhật lên **`100%`**.
  - **Bỏ chọn bằng bàn phím:** Dùng phím `Space` bỏ chọn mục 2 $\rightarrow$ Tiến độ giảm tương ứng về **`50%`**.
  - **Bỏ chọn bằng chuột:** Click bỏ chọn mục 1 $\rightarrow$ Tiến độ giảm tương ứng về **`0%`**.
- **Kiểm tra tải lại giữ nguyên trạng thái (d):**
  - Tick chọn lại mục 1 (tiến độ `50%`), xác nhận dữ liệu đã được ghi vào `localStorage` (`completed: true`).
  - Reload lại trang: Mục 1 vẫn giữ trạng thái checked, mục 2 unchecked và tiến độ duy trì chính xác **`50%`**.
  - Dọn sạch dữ liệu fixture sau khi kiểm thử.

---

## 5. Giới Hạn Phạm Vi & Phần Chưa Kiểm Chứng

1. **Đồng bộ hóa API Backend:** Tính năng Date Planner và Food Roulette hiện tại trên frontend đang lưu trữ cục bộ qua `localStorage`. Do backend chưa hỗ trợ các endpoint lưu trữ này, tính năng chưa thể kiểm thử việc đồng bộ lên cơ sở dữ liệu từ xa.
2. **UI tạo mới Date Plan:** Bản thân giao diện Date Planner hiện chưa có form để người dùng tự tạo một kế hoạch hẹn hò mới từ UI; việc kiểm tra checklist được thực hiện qua fixture nạp trong context kiểm thử (theo đúng chỉ dẫn của đề bài).
3. **Thao tác chạm trên màn hình cảm ứng di động thật (Physical Touch Events):** Các tương tác đã được xác thực qua sự kiện chuột, bàn phím và DOM event trên engine trình duyệt; chưa thực hiện kiểm thử cử chỉ vuốt chạm trực tiếp trên thiết bị di động vật lý.

---

## 6. Tổng Kết Trạng Thái Git

Các thay đổi chỉ giới hạn trong phạm vi yêu cầu của frontend:
- `src/FE/aura-of-intimacy/package.json`
- `src/FE/aura-of-intimacy/package-lock.json`
- `src/FE/aura-of-intimacy/src/components/DatePlannerScreen.tsx`
- `src/FE/aura-of-intimacy/src/components/FoodRouletteScreen.tsx`

Toàn bộ các quy tắc về mã nguồn, không commit/push tự ý và bảo vệ dữ liệu người dùng đã được tuân thủ nghiêm ngặt.
