import { it, expect } from "vitest";
import { template, preview, read, csv, workbook } from "./month";
const month = "2028-02",
  current = { version: 0 };
function sample() {
  const grid = template(month, current);
  grid[1].fill("AM", 1);
  grid[2].fill("PM", 1);
  return grid;
}
it("round trips both formats including blank trailing days", async () => {
  const grid = sample();
  for (const file of [
    new File([csv(grid)], "test.csv"),
    new File([await workbook(grid)], "test.xlsx"),
  ]) {
    const rows = await read(file);
    expect(rows).toEqual(grid);
    const result = preview(rows, month, current);
    expect(result.errors).toEqual([]);
    expect(result.assignments).toHaveLength(58);
  }
});
it("reports stale template, duplicate ID and invalid cell together", () => {
  const grid = sample();
  grid[3][0] = "E2";
  grid[2][29] = "X";
  const errors = preview(grid, month, { version: 1 }).errors.join();
  for (const cell of ["A1", "A4", "AD3"]) expect(errors).toContain(cell);
});
it("shows removals and checks rest", () => {
  const grid = sample();
  const plan = preview(grid, month, current);
  grid[1][2] = "";
  grid[3][2] = "AM";
  expect(preview(grid, month, { version: 0, plan }).changes).toHaveLength(2);
  grid[2][2] = "AM";
  expect(preview(grid, month, current).errors.join()).toContain("11 小時");
});
