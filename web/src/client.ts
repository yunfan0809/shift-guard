import { ref } from "vue";
export const demo = import.meta.env.MODE === "demo";
export const error = ref(""),
  pending = ref(false);
let token = sessionStorage.getItem("session-shift-guard");
export async function api<T>(path: string, body?: unknown): Promise<T> {
  if (!token) {
    const res = await fetch("/api/session", { method: "POST" });
    if (!res.ok) throw Error("無法建立示範連線");
    token = (await res.json()).token;
    sessionStorage.setItem("session-shift-guard", String(token));
  }
  const res = await fetch("/api/" + path, {
    method: body === undefined ? "GET" : "POST",
    headers: {
      "Content-Type": "application/json",
      Accept: "application/json",
      Authorization: "Bearer " + token,
    },
    body: JSON.stringify(body),
  });
  if (res.status === 401) {
    sessionStorage.removeItem("session-shift-guard");
    token = null;
    throw Error("工作階段已失效，請重新操作以建立新階段");
  }
  if (res.status === 409) throw Error("資料已更新，請重新整理並重新比對");
  if (res.status === 429) throw Error("模型忙碌中，請稍後再試");
  const data = await res.json();
  if (!res.ok) throw Error(data.message || data.detail || "請檢查輸入格式");
  return data;
}
export function reset() {
  sessionStorage.removeItem("session-shift-guard");
  location.reload();
}
export async function task(fn: () => Promise<void>) {
  if (pending.value) return;
  pending.value = true;
  error.value = "";
  try {
    await fn();
  } catch (e) {
    error.value = (e as Error).message;
  } finally {
    pending.value = false;
  }
}
