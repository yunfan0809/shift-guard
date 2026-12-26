<script setup lang="ts">
import { ref, onMounted } from "vue";
import { api, error, demo, pending, task } from "./client";
defineProps<{ live: boolean }>();
type Candidate = { employeeId:string; preference:number; assignedMinutes:number };
type Item = {
  id:string;
  original:{ input?:{row:number;plan:{assignments:{shiftId:string;employeeId:string}[]}}; recommended:string; candidates:Candidate[]; model:string; attempts:number; elapsedMs:number };
  decision?:{ employeeId:string; reason:string; before:number; after:number } | null;
};
const items = ref<Item[]>([]), active = ref<Item>(), choice = ref(""), reason = ref("");
const preferences = ref<Record<string, number>>({ E2:1, E3:0 });
const path = "reviews/proposals";
const reviewDialog = ref<HTMLDialogElement>();
const opened = ref(false);
const drafts = new Map<string, {choice:string; reason:string}>();
function inspect(item:Item) {
  select(item);
  opened.value = true;
  reviewDialog.value?.showModal();
  if (reviewDialog.value) reviewDialog.value.scrollTop = 0;
}
function select(item:Item) {
  if (active.value && !active.value.decision)
    drafts.set(active.value.id, {choice:choice.value, reason:reason.value});
  if (item.decision) drafts.delete(item.id);
  for (const id of drafts.keys()) if (!items.value.some(x=>x.id===id)) drafts.delete(id);
  const draft = drafts.get(item.id);
  active.value = item;
  choice.value = draft?.choice ?? item.original.recommended;
  reason.value = draft?.reason ?? "";
}
onMounted(async () => {
  if (demo) return;
  await task(async () => {
    items.value = await api<Item[]>(path);
    if (items.value.length) select(items.value[0]);
  });
});
function propose(mode:string) {
  task(async () => {
    const plan = {employees:["E1","E2","E3"],minimumRestMinutes:660,
      shifts:[{id:"night",start:"2027-01-01T16:00:00",end:"2027-01-02T00:00:00",required:1,breaks:[]}],
      assignments:[{shiftId:"night",employeeId:"E1"}],leave:[{shiftId:"night",employeeId:"E1"}]};
    const candidates = Object.entries(preferences.value).map(([employeeId, preference]) =>
      ({employeeId, preference, assignedMinutes:0})).sort((a,b)=>b.preference-a.preference);
    const item:Item = demo ? {id:crypto.randomUUID(), original:{
      candidates,recommended:candidates[0].employeeId,model:"前端模擬",attempts:0,elapsedMs:0
    }} : await api<Item>(path,{plan,row:0,mode,preferences:preferences.value});
    items.value = [item,...items.value].slice(0,10);
    select(item);
  });
}
function decide() {
  task(async () => {
    const item = active.value!;
    const decision = {employeeId:choice.value,reason:reason.value.trim()};
    const score = (id:string)=>item.original.candidates.find(x=>x.employeeId===id)!.preference;
    const saved = demo ? {...item, decision:{...decision,before:score(item.original.recommended),
      after:score(decision.employeeId)}} : await api<Item>(path+"/"+item.id+"/decision",decision);
    items.value = items.value.map(x=>x.id===saved.id?saved:x);
    select(saved);
  });
}
</script>
<template>
  <main>
    <section>
      <small>03　REPLACEMENT</small>
      <h2>臨時替班 · 1 月 1 日晚班</h2>
      <p>E1 已請假。調整另外兩位員工的偏好，產生一份替班提案。</p>
      <label v-for="id in ['E2','E3']" :key="id">{{ id }} 的晚班偏好
        <select v-model.number="preferences[id]">
          <option :value="1">願意</option><option :value="0">皆可</option><option :value="-1">不偏好</option>
        </select>
      </label>
      <div class="controls">
        <button :disabled="pending" @click="propose('offline')">{{ demo ? '模擬提案' : '離線提案' }}</button>
        <button v-if="live" :disabled="pending" @click="propose('live')">模型提案（付費）</button>
      </div>
      <p>{{demo ? '瀏覽器模擬，重新整理後清空。' : '提案與決定會儲存在本機資料庫。'}} 不發布班表。</p>
    </section>
    <aside>
      <small>04　HUMAN REVIEW</small>
      <h2>審查與改選</h2>
      <dialog id="proposal-detail" ref="reviewDialog" aria-labelledby="proposal-heading" @close="opened=false">
        <div class="line">
          <h2 id="proposal-heading">{{active?.decision ? '已審提案' : '待審提案'}} · {{active?.id.slice(0,6)}}</h2>
          <button class="quiet" autofocus @click="reviewDialog?.close()">關閉</button>
        </div>
        <p v-if="error" role="alert">{{error}}</p>
        <div v-for="c in active?.original.candidates" :key="c.employeeId" class="line">
          <b>{{c.employeeId}}</b> 偏好 {{c.preference}} · 已排 {{c.assignedMinutes}} 分鐘
        </div>
      </dialog>
      <template v-if="active">
        <Teleport to="#proposal-detail" :disabled="!opened">
        <div class="proposal-body">
        <p v-if="active.original.input">原班次 {{active.original.input.plan.assignments[active.original.input.row].shiftId}} · 原人員 {{active.original.input.plan.assignments[active.original.input.row].employeeId}}</p>
        <p>{{active.original.model}} 建議 {{active.original.recommended}} · 模型呼叫 {{active.original.attempts}} 次 · {{active.original.elapsedMs}} ms</p>
        <p v-if="active.decision">確認 {{active.decision.employeeId}} · 偏好分數 {{active.decision.before}} → {{active.decision.after}}<br>{{active.decision.reason}}</p>
        <template v-else>
          <label>本次人選<select v-model="choice">
            <option v-for="c in active.original.candidates" :key="c.employeeId" :value="c.employeeId">{{c.employeeId}} · 偏好 {{c.preference}}</option>
          </select></label>
          <label>審查原因<input v-model="reason" maxlength="200" placeholder="請勿填寫個資"></label>
          <button :disabled="pending || !reason.trim()" @click="decide">記錄決定</button>
        </template>
        </div>
        </Teleport>
        <h3>提案紀錄</h3>
        <div class="controls"><button v-for="x in items" :key="x.id" class="quiet" :disabled="pending" aria-haspopup="dialog" :class="{ selectedRow: x.id===active.id }" @click="inspect(x)">{{x.id.slice(0,6)}} · {{x.decision?'已審':'待審'}}</button></div>
      </template>
      <p v-else>先產生提案，再比較原始建議與人工決定。</p>
    </aside>
  </main>
</template>
<style scoped>
input { box-sizing:border-box; width:100%; padding:10px; font:inherit; margin:6px 0 12px; }
</style>
