<script setup lang="ts">
import Monthly from "./Monthly.vue";
import { ref, onMounted } from "vue";
import { api, demo, pending, task } from "./client";
import { valid, conflict, review, type Run } from "./model";
import ProposalPanel from "./ProposalPanel.vue";
import Frame from "./Frame.vue";
const historyDialog = ref<HTMLDialogElement>();
function inspect(run: Run) {
  current.value = run;
  historyDialog.value?.showModal();
  if (historyDialog.value) historyDialog.value.scrollTop = 0;
}
const ready = ref(demo);
const mode = ref("repair"),
  raw = ref(conflict),
  live = ref(false),
  history = ref<Run[]>([]),
  current = ref<Run>();
onMounted(() => {
  if (!demo)
    task(async () => {
      live.value = (await api<{ live: boolean }>("config")).live;
      history.value = await api("reviews");
      current.value = history.value[0];
      ready.value = true;
    });
});
function run() {
  task(async () => {
    const item = demo
      ? review(mode.value, raw.value)
      : await api<Run>("reviews", {
          mode: mode.value,
          raw: mode.value === "live" ? null : raw.value,
        });
    history.value = [item, ...history.value].slice(0, 10);
    current.value = item;
  });
}
</script>
<template>
  <Frame
    ><Monthly />
    <main>
      <section>
        <small>01　MODEL INPUT</small>
        <h2>輸入候選班表</h2>
        <p>
          每天早晚各一人，每人每天最多一班。晚班後不能接早班，Bo 第 2
          天早班請假。
        </p>
        <label
          >回應策略<select v-model="mode">
            <option value="repair">模擬修正 · 第三次提供合規班表</option>
            <option value="repeat">重送相同內容 · 最多三次</option>
            <option v-if="live" value="live">OpenAI 即時生成（會計費）</option>
          </select></label
        >
        <template v-if="mode !== 'live'">
          <div class="controls">
            <button class="quiet" @click="raw = conflict">衝突案例</button
            ><button class="quiet" @click="raw = '{'">破損 JSON</button
            ><button class="quiet" @click="raw = valid">合規案例</button>
          </div>
          <label
            >首次輸出<textarea
              spellcheck="false"
              rows="8"
              maxlength="4096"
              v-model="raw"
            ></textarea>
          </label>
        </template>
        <p v-else>將送出固定排班規格及錯誤回饋，最多呼叫三輪。</p>
        <button class="wide" :disabled="pending" @click="run">
          {{
            pending
              ? "驗證中…"
              : mode === "live"
                ? "呼叫 OpenAI 並驗證"
                : "執行驗證 →"
          }}
        </button>
      </section>
      <aside aria-live="polite">
        <div class="banner">
          最近選取的結果<strong>{{
            !current
              ? "等待驗證"
              : current.result.schedule
                ? "班表可採用"
                : "轉人工覆核"
          }}</strong>
          <p v-if="current">
            執行 {{ current.result.trace.length }} 輪 · {{ current.mode }} ·
            {{ current.id.slice(0, 8) }}
          </p>
        </div>
        <template v-if="current">
          <div
            v-for="day in [1, 2]"
            v-show="current.result.schedule"
            class="line"
          >
            <b>第 {{ day }} 天</b
            ><span
              v-for="r in current.result.schedule?.filter((r) => r.day === day)"
              >{{ r.shift }}　{{ r.staff }}</span
            >
          </div>
          <h3>逐輪檢查 · 展開查看原文</h3>
          <details
            v-for="t in current.result.trace"
            :key="current.id + t.number"
          >
            <summary>
              0{{ t.number }}　{{ t.errors.join("、") || "檢查通過" }}
            </summary>
            <code>{{ t.raw }}</code>
          </details>
        </template>
        <p v-else>
          先執行預設案例，再把回應策略改為「重送相同內容」，觀察人工覆核的觸發條件。
        </p>
        <h3>最近 10 筆</h3>
        <div
          v-for="r in history"
          :key="r.id"
          class="line"
          :class="{ selectedRow: current?.id === r.id }"
        >
          <code>{{ r.id.slice(0, 8) }}</code>{{
            r.result.schedule ? "通過" : "待覆核"
          }}
          · {{ r.result.trace.length }} 輪<button
            class="quiet"
            aria-haspopup="dialog"
            @click="inspect(r)"
          >
            回看
          </button>
        </div>
        <dialog ref="historyDialog" aria-labelledby="run-heading">
          <div class="line">
            <h2 id="run-heading">驗證紀錄 · {{ current?.id.slice(0, 8) }}</h2>
            <button class="quiet" autofocus @click="historyDialog?.close()">
              關閉
            </button>
          </div>
          <template v-if="current">
            <p>
              {{ current.mode }} · 共 {{ current.result.trace.length }} 輪 ·
              {{ current.result.schedule ? "班表可採用" : "轉人工覆核" }}
            </p>
            <div v-for="step in current.result.trace" :key="step.number">
              <h3>
                第 {{ step.number }} 輪 ·
                {{ step.errors.join("、") || "檢查通過" }}
              </h3>
              <pre>{{ step.raw }}</pre>
            </div>
          </template>
        </dialog>
      </aside>
    </main>
    <ProposalPanel v-if="ready" :live="live"
  /></Frame>
</template>
