<script setup lang="ts">
import { ref, computed } from "vue";
import { api, demo, pending, task } from "./client";
import { read, preview, template, csv, workbook, type Snapshot } from "./month";
const today = new Date();
const month = ref(
  today.getFullYear() + "-" + String(today.getMonth() + 1).padStart(2, "0"),
);
const path = computed(() => "reviews/months/" + month.value);
const memory = new Map<string, Snapshot>();
const current = ref<Snapshot>({ version: 0 }),
  rows = ref<string[][]>(),
  message = ref("");
const report = computed(() =>
  rows.value ? preview(rows.value, month.value, current.value) : null,
);
function clear() {
  rows.value = undefined;
  message.value = "";
}
async function refresh() {
  clear();
  if (
    !/^[0-9]{4}-(0[1-9]|1[012])$/.test(month.value) ||
    month.value < "1900-01" ||
    month.value > "9998-12"
  )
    throw Error("請選擇有效月份");
  current.value = demo
    ? (memory.get(month.value) ?? { version: 0 })
    : await api<Snapshot>(path.value);
}
function download(data: BlobPart, name: string) {
  const a = document.createElement("a");
  a.href = URL.createObjectURL(new Blob([data]));
  a.download = month.value + "-" + name;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 2000);
}
function getFile(excel: boolean) {
  task(async () => {
    await refresh();
    const grid = template(month.value, current.value);
    download(
      excel ? await workbook(grid) : csv(grid),
      excel ? "shift.xlsx" : "shift.csv",
    );
    message.value =
      "已下載 V" + current.value.version + " 範本，填妥後請選擇檔案。";
  });
}
function upload(event: Event) {
  const el = event.target as HTMLInputElement,
    file = el.files?.[0];
  el.value = "";
  if (file)
    task(async () => {
      await refresh();
      rows.value = await read(file);
    });
}
function confirmImport() {
  task(async () => {
    const data = report.value;
    if (!data || data.errors.length || !data.changes.length) return;
    const version = current.value.version;
    current.value = demo
      ? { version: version + 1, plan: { assignments: data.assignments } }
      : await api<Snapshot>(path.value, { version, rows: rows.value });
    if (demo) memory.set(month.value, current.value);
    clear();
    message.value = "已整批匯入 " + month.value + " V" + current.value.version;
  });
}
</script>
<template>
  <section class="monthly">
    <small>MONTHLY IMPORT</small>
    <h2>月班表匯入</h2>
    <p>
      下載範本後，每日各填一人。AM 08–16 時、PM 16–24 時，開班 4 小時後休息 30
      分鐘。空白表示尚未排班，會清除該格原班次。
    </p>
    <div class="tools">
      <input
        aria-label="班表月份"
        type="month"
        v-model="month"
        @input="clear"
        :disabled="pending"
      />
      <button class="quiet" :disabled="pending" @click="getFile(false)">
        下載 CSV
      </button>
      <button class="quiet" :disabled="pending" @click="getFile(true)">
        下載 Excel
      </button>
      <input
        aria-label="上傳月班表"
        type="file"
        accept=".csv,.xlsx"
        :disabled="pending"
        @change="upload"
      />
    </div>
    <p role="status">{{ message }}</p>
    <template v-if="report && rows">
      <div class="scroll">
        <table>
          <tbody>
            <tr v-for="(row, r) in rows" :key="r">
              <td v-for="(v, d) in row" :key="d">{{ v || "—" }}</td>
            </tr>
          </tbody>
        </table>
      </div>
      <div v-if="report.errors.length" role="alert">
        <strong>{{ report.errors.length }} 項錯誤，整批未匯入</strong>
        <button
          class="quiet"
          @click="download(report.errors.join('\n'), 'errors.txt')"
        >
          下載錯誤報告
        </button>
        <ul>
          <li v-for="e in report.errors">{{ e }}</li>
        </ul>
      </div>
      <template v-else>
        <h3>
          與 V{{ current.version }} 比較 · {{ report.changes.length }} 筆異動
        </h3>
        <ul>
          <li v-for="item in report.changes">{{ item }}</li>
        </ul>
        <div class="tools">
          <button
            :disabled="pending || !report.changes.length"
            @click="confirmImport"
          >
            確認整批匯入
          </button>
          <button
            class="quiet"
            @click="
              download(
                JSON.stringify(
                  { month, assignments: report.assignments },
                  null,
                  2,
                ),
                'assignments.json',
              )
            "
          >
            下載標準化指派 JSON
          </button>
        </div></template
      >
      <button class="quiet" :disabled="pending" @click="clear">取消預覽</button>
    </template>
  </section>
</template>
<style scoped>
.monthly {
  margin-bottom: 20px;
  min-width: 0;
}
.tools {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 12px;
}
input {
  max-width: 100%;
  width: auto;
}
.scroll,
ul {
  overflow: auto;
  max-height: 14rem;
  margin: 1rem 0;
}
td {
  white-space: nowrap;
  padding: 6px;
  border: 1px solid #89999955;
}
li {
  overflow-wrap: anywhere;
}
</style>
