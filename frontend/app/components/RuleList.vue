<script setup lang="ts">
import type { DetectionRule, Paged } from '~/utils/models'
import { checkRuleDraft, durationMinutes, toRuleBody, type RuleDraft } from '~~/shared/utils/rule'

const api = useApi()
const form = useSubmit()
const active = ref(ALL)

const rules = usePaged(cursor => api<Paged<DetectionRule>>('/admin/detection-rules', {
  query: { isActive: active.value === ALL ? undefined : active.value, cursor },
}))
onMounted(rules.reload)

const editing = ref(false)
const target = ref<DetectionRule | null>(null)
const toggling = ref<DetectionRule | null>(null)

const blank: RuleDraft = {
  name: '', metric: 'AUTH_FAILURE_COUNT', windowMinutes: 1, operator: 'GT', thresholdType: 'static',
  value: 50, multiplier: 10, baseline: 'P95', action: 'Notify', cooldownMinutes: 10,
}
const draft = reactive<RuleDraft>({ ...blank })

function open(rule: DetectionRule | null) {
  form.reset()
  target.value = rule
  Object.assign(draft, blank)
  if (rule) {
    const { condition } = rule
    Object.assign(draft, {
      name: rule.name,
      metric: condition.metric,
      windowMinutes: durationMinutes(condition.window) ?? blank.windowMinutes,
      operator: condition.operator,
      thresholdType: condition.threshold.type,
      action: rule.action,
      cooldownMinutes: durationMinutes(rule.cooldown) ?? blank.cooldownMinutes,
      ...(condition.threshold.type === 'static'
        ? { value: condition.threshold.value }
        : { multiplier: condition.threshold.multiplier, baseline: condition.threshold.baseline }),
    })
  }
  editing.value = true
}

async function save() {
  if (!(await form.submit(checkRuleDraft(draft), async () => {
    await (target.value
      ? api(`/admin/detection-rules/${encodeURIComponent(target.value.ruleId)}`, { method: 'PUT', body: toRuleBody(draft) })
      : api('/admin/detection-rules', { method: 'POST', body: { name: draft.name.trim(), ...toRuleBody(draft) } }))
  }))) return

  editing.value = false
  await (target.value ? rules.reload() : rules.search())
}

function openToggle(rule: DetectionRule) {
  form.reset()
  toggling.value = rule
}

async function toggle() {
  const rule = toggling.value!
  if (await form.submit(null, async () => {
    await api(`/admin/detection-rules/${encodeURIComponent(rule.ruleId)}/toggle`, {
      method: 'POST', body: { isActive: !rule.isActive },
    })
  })) {
    toggling.value = null
    await rules.reload()
  }
}

function threshold(rule: DetectionRule) {
  const t = rule.condition.threshold
  return t.type === 'static' ? String(t.value) : `基線 ${t.baseline} 的 ${t.multiplier} 倍`
}
</script>

<template>
  <div class="flex flex-wrap items-end justify-between gap-2">
    <UFormField label="啟用狀態">
      <USelect
        v-model="active"
        :items="[{ label: '全部', value: ALL }, { label: '啟用', value: 'true' }, { label: '停用', value: 'false' }]"
        class="w-32"
        @update:model-value="rules.search()"
      />
    </UFormField>
    <UButton
      color="neutral"
      icon="i-lucide-plus"
      @click="open(null)"
    >
      建立規則
    </UButton>
  </div>

  <ListState
    :loading="rules.loading.value"
    :error="rules.error.value"
    :empty="rules.items.value.length === 0"
    empty-text="還沒有偵測規則。"
    @retry="rules.reload()"
  >
    <ul class="divide-y divide-neutral-200 rounded-lg border border-neutral-200 bg-white">
      <li
        v-for="rule in rules.items.value"
        :key="rule.ruleId"
        class="flex flex-col gap-2 p-3 sm:flex-row sm:items-center sm:justify-between"
      >
        <div class="min-w-0 space-y-1">
          <p class="flex flex-wrap items-center gap-2 font-medium">
            <span class="break-all">{{ rule.name }}</span>
            <UBadge
              :color="rule.isActive ? 'success' : 'neutral'"
              variant="outline"
            >
              {{ rule.isActive ? '啟用' : '停用' }}
            </UBadge>
          </p>
          <p class="text-sm text-neutral-600">
            {{ METRICS[rule.condition.metric] ?? rule.condition.metric }} {{ rule.condition.operator === 'GT' ? '大於' : '大於等於' }}
            {{ threshold(rule) }}（時間窗 {{ rule.condition.window }}），{{ rule.action === 'Lock' ? '鎖定金鑰' : '發送通知' }}，冷卻 {{ rule.cooldown }}
          </p>
        </div>
        <div class="flex gap-2">
          <UButton
            color="neutral"
            variant="outline"
            size="sm"
            @click="open(rule)"
          >
            編輯
          </UButton>
          <UButton
            color="neutral"
            variant="outline"
            size="sm"
            @click="openToggle(rule)"
          >
            {{ rule.isActive ? '停用' : '啟用' }}
          </UButton>
        </div>
      </li>
    </ul>
  </ListState>
  <PagerBar
    :page="rules.page.value"
    :total="rules.total.value"
    :has-more="rules.hasMore.value"
    :loading="rules.loading.value"
    @previous="rules.previous()"
    @next="rules.next()"
  />

  <FormModal
    v-model:open="editing"
    :title="target ? `編輯規則「${target.name}」` : '建立偵測規則'"
    confirm-label="儲存"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @submit="save"
    @refresh="rules.reload()"
  >
    <UFormField
      label="名稱"
      required
      :help="target ? '名稱建立後不可變更。' : undefined"
    >
      <UInput
        v-model="draft.name"
        class="w-full"
        :disabled="target !== null"
      />
    </UFormField>
    <UFormField label="指標">
      <USelect
        v-model="draft.metric"
        :items="options(METRICS)"
        class="w-full"
      />
    </UFormField>
    <div class="grid grid-cols-2 gap-3">
      <UFormField label="時間窗（分鐘）">
        <UInput
          v-model.number="draft.windowMinutes"
          type="number"
          class="w-full"
        />
      </UFormField>
      <UFormField label="比較">
        <USelect
          v-model="draft.operator"
          :items="[{ label: '大於', value: 'GT' }, { label: '大於等於', value: 'GTE' }]"
          class="w-full"
        />
      </UFormField>
    </div>
    <UFormField label="門檻類型">
      <USelect
        v-model="draft.thresholdType"
        :items="[{ label: '固定值', value: 'static' }, { label: '相對基線', value: 'baseline' }]"
        class="w-full"
      />
    </UFormField>
    <UFormField
      v-if="draft.thresholdType === 'static'"
      label="門檻值"
    >
      <UInput
        v-model.number="draft.value"
        type="number"
        class="w-full"
      />
    </UFormField>
    <div
      v-else
      class="grid grid-cols-2 gap-3"
    >
      <UFormField label="倍數">
        <UInput
          v-model.number="draft.multiplier"
          type="number"
          class="w-full"
        />
      </UFormField>
      <UFormField label="基線">
        <USelect
          v-model="draft.baseline"
          :items="[{ label: 'P95', value: 'P95' }, { label: '平均', value: 'AVG' }]"
          class="w-full"
        />
      </UFormField>
    </div>
    <div class="grid grid-cols-2 gap-3">
      <UFormField label="動作">
        <USelect
          v-model="draft.action"
          :items="[{ label: '通知', value: 'Notify' }, { label: '鎖定金鑰', value: 'Lock' }]"
          class="w-full"
        />
      </UFormField>
      <UFormField label="冷卻（分鐘）">
        <UInput
          v-model.number="draft.cooldownMinutes"
          type="number"
          class="w-full"
        />
      </UFormField>
    </div>
  </FormModal>

  <FormModal
    v-if="toggling"
    :open="true"
    :title="`${toggling.isActive ? '停用' : '啟用'}規則「${toggling.name}」`"
    confirm-label="確認"
    :pending="form.pending.value"
    :invalid="form.invalid.value"
    :error="form.error.value"
    @update:open="toggling = null"
    @submit="toggle"
    @refresh="rules.reload()"
  >
    <p class="text-sm">
      偵測規則是平台層級設定，會影響所有租戶。
    </p>
  </FormModal>
</template>
