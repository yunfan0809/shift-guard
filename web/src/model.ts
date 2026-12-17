type Slot = { day: number; shift: string; staff: string };
type Step = { number: number; raw: string; errors: string[] };
export type Run = {
  id: string;
  mode: string;
  result: { schedule: Slot[] | null; trace: Step[] };
};
export function sample(staff: string[]) {
  return JSON.stringify(
    staff.map((staff, i) => ({
      day: i < 2 ? 1 : 2,
      shift: i % 2 ? "PM" : "AM",
      staff,
    })),
  ).replaceAll("},{", "},\n{");
}
export const valid = sample(["Aya", "Bo", "Kai", "Aya"]);
export const conflict = sample(["Aya", "Kai", "Bo", "Bo"]);
function check(raw: string) {
  let rows: Slot[];
  try {
    rows = JSON.parse(raw);
  } catch {
    return ["JSON 格式錯誤或欄位不符"];
  }
  if (
    !Array.isArray(rows) ||
    rows.length !== 4 ||
    rows.some(
      (r) =>
        !r ||
        Object.keys(r).sort().join() !== "day,shift,staff" ||
        ![1, 2].includes(r.day) ||
        !["AM", "PM"].includes(r.shift) ||
        !["Aya", "Bo", "Kai"].includes(r.staff),
    )
  )
    return ["需四筆有效班次，請檢查日期、班別和名單"];
  const errors = [];
  if (new Set(rows.map((r) => r.day + r.shift)).size !== 4)
    errors.push("班次重複或缺漏");
  if (new Set(rows.map((r) => r.day + r.staff)).size !== 4)
    errors.push("同一人一天超過一班");
  if (rows.some((r) => r.day === 2 && r.shift === "AM" && r.staff === "Bo"))
    errors.push("Bo 第二天早班請假");
  if (
    rows.some(
      (r) =>
        r.day === 1 &&
        r.shift === "PM" &&
        rows.some(
          (s) => s.day === 2 && s.shift === "AM" && s.staff === r.staff,
        ),
    )
  )
    errors.push("晚班後接早班，休息不足");
  return errors;
}
export function review(mode: string, input: string): Run {
  const trace: Step[] = [];
  const id = crypto.randomUUID();
  for (let number = 1; number <= 3; number++) {
    const raw =
      number === 1 || mode === "repeat" ? input : number === 2 ? "{" : valid;
    const errors = check(raw);
    trace.push({ number, raw, errors });
    if (!errors.length)
      return { id, mode, result: { schedule: JSON.parse(raw), trace } };
  }
  return { id, mode, result: { schedule: null, trace } };
}
