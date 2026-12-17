import { it, expect } from "vitest";
import { review, valid, conflict, sample } from "./model";
it.each([
  "{",
  "[]",
  "null",
  conflict,
  sample(["Bo", "Aya", "Aya", "Kai"]),
  valid.replace("AM", "PM"),
])("blocks %s", (raw) => {
  const { result } = review("repeat", raw);
  expect(result.schedule).toBeNull();
  expect(result.trace).toHaveLength(3);
});
it("repairs", () =>
  expect(review("repair", conflict).result.schedule).toHaveLength(4));
it("stops early", () =>
  expect(review("repeat", valid).result.trace).toHaveLength(1));
