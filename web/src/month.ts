import Papa from "papaparse";
export const staff = ["E1", "E2", "E3"];
type Assignment = { employeeId: string; shiftId: string };
export type Snapshot = {
  version: number;
  plan?: { assignments: Assignment[] };
};
export function template(month: string, current: Snapshot) {
  const [year, m] = month.split("-").map(Number);
  const days = Array.from(
    { length: new Date(Date.UTC(year, m, 0)).getUTCDate() },
    (_, i) => String(i + 1),
  );
  const assigned = new Map(
    current.plan?.assignments.map((a) => [
      a.employeeId + "-" + a.shiftId.split("-")[0],
      a.shiftId.split("-")[1],
    ]),
  );
  return [
    ["SG1/" + month + "/V" + current.version, ...days],
    ...staff.map((id) => [
      id,
      ...days.map((day) => assigned.get(id + "-" + day) ?? ""),
    ]),
  ];
}
function column(n: number): string {
  return n < 26
    ? String.fromCharCode(65 + n)
    : "A" + String.fromCharCode(65 + n - 26);
}
export function preview(rows: string[][], month: string, current: Snapshot) {
  const base = template(month, current),
    errors: string[] = [],
    changes: string[] = [],
    assignments: Assignment[] = [];
  const seen = new Set<string>();
  rows.forEach((row, r) => {
    const id = row[0],
      before = r ? base.find((x) => x[0] === id) : base[0];
    if (r && (!staff.includes(id) || seen.has(id)))
      errors.push(
        "A" + (r + 1) + "「" + id + "」請填未重複的員工編號 " + staff.join("/"),
      );
    if (r) seen.add(id);
    if (row.length !== base[0].length)
      errors.push(
        "第 " +
          (r + 1) +
          " 列需有 " +
          base[0].length +
          " 欄，請保留空格與完整日期",
      );
    row.forEach((value, d) => {
      const cell = column(d) + (r + 1) + "「" + value + "」";
      if (!r) {
        if (value !== base[0][d])
          errors.push(
            cell + " 應為 " + (base[0][d] ?? "無此欄") + "，請下載最新範本",
          );
        return;
      }
      if (!d) return;
      if (!["", "AM", "PM"].includes(value)) {
        errors.push(cell + " 請填 AM、PM 或留空");
        return;
      }
      if (value) {
        assignments.push({ employeeId: id, shiftId: d + "-" + value });
        if (value === "AM" && row[d - 1] === "PM")
          errors.push(cell + " 前一日晚班後休息不足 11 小時，請調整人選");
      }
      if (before && before[d] !== value)
        changes.push(
          id +
            " · " +
            d +
            " 日　" +
            (before[d] || "未排") +
            " → " +
            (value || "未排"),
        );
    });
  });
  for (const id of staff)
    if (!seen.has(id)) errors.push("A 欄缺少 " + id + "，請補回整列");
  if (!rows.length) errors.push("A1 缺少版本，請下載最新範本");
  for (let d = 1; d < base[0].length; d++)
    for (const code of ["AM", "PM"]) {
      const count = rows.slice(1).filter((row) => row[d] === code).length;
      if (count !== 1)
        errors.push(
          column(d) +
            "2:" +
            column(d) +
            "4 · " +
            d +
            " 日 " +
            code +
            " 已排 " +
            count +
            " 人，請調整為 1 人",
        );
    }
  return { errors, changes, assignments };
}
export function csv(rows: string[][]) {
  return "\uFEFF" + Papa.unparse(rows);
}
export async function workbook(rows: string[][]) {
  const { default: Excel } = await import("exceljs");
  const book = new Excel.Workbook(),
    sheet = book.addWorksheet("月班表");
  sheet.addRows(rows);
  sheet.getColumn(1).width = 24;
  sheet.getRow(1).font = { bold: true };
  sheet.views = [{ state: "frozen", xSplit: 1, ySplit: 1 }];
  return book.xlsx.writeBuffer();
}
export async function read(file: File) {
  if (file.size > 256 * 1024) throw Error("檔案上限 256 KB");
  if (/\.csv$/i.test(file.name)) {
    const parsed = Papa.parse<string[]>(
      (await file.text()).replace(/[\r\n]+$/, ""),
      { delimiter: "," },
    );
    if (parsed.errors.length)
      throw Error(
        parsed.errors
          .map(
            (e) => "CSV 第 " + ((e.row ?? 0) + 1) + " 列格式錯誤，請確認引號",
          )
          .join("、"),
      );
    if (parsed.data.length > 32 || parsed.data.some((r) => r.length > 64))
      throw Error("超出月班表範圍，請下載最新版");
    return parsed.data.map((row) => row.map((s) => s.trim()));
  }
  if (!/\.xlsx$/i.test(file.name)) throw Error("僅支援 CSV 或 XLSX");
  const { default: Excel } = await import("exceljs");
  const book = new Excel.Workbook();
  try {
    await book.xlsx.load(await file.arrayBuffer());
  } catch {
    throw Error("無法讀取 Excel，請使用未加密的 XLSX 範本");
  }
  const s = book.worksheets[0];
  if (book.worksheets.length !== 1 || s.rowCount > 32 || s.columnCount > 64)
    throw Error("請保留單一工作表與範本大小");
  return Array.from({ length: s.rowCount }, (_, r) =>
    Array.from({ length: s.columnCount }, (_, d) => {
      const v = s.getCell(r + 1, d + 1).value;
      return v == null
        ? ""
        : typeof v === "object"
          ? "[請使用純文字]"
          : String(v).trim();
    }),
  );
}
