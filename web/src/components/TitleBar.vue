<script setup lang="ts">
import { NotificationIcon } from 'tdesign-icons-vue-next';
import { state } from '@/stores/app';
</script>

<template>
  <header class="titlebar">
    <div class="titlebar-left">
      <NotificationIcon class="bell" />
      <span class="welcome">Cloudflare IP 优选</span>
      <span class="sub">每小时自动检测并上传 GitHub</span>
    </div>
    <div class="titlebar-right">
      <span class="runtime" :class="{ on: state.progress.running }">
        <span class="runtime-dot"></span>
        {{ state.progress.running ? '检测中' : '空闲' }}
      </span>
    </div>
  </header>
</template>

<style scoped>
.titlebar {
  height: 50px;
  flex: none;
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 0 18px;
  border-bottom: 1px solid #f0f2f5;
  background: #fff;
  user-select: none;
}

.titlebar-left {
  display: flex;
  align-items: center;
  gap: 7px;
  font-size: 13px;
  color: var(--text-1);
  min-width: 0;
}

.bell {
  color: var(--brand);
  font-size: 16px;
  flex: none;
}

.sub {
  color: var(--text-3);
  font-size: 12px;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.runtime {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: #8a94a6;
  font-size: 12.5px;
}

.runtime-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: #c2c9d6;
}

.runtime.on {
  color: #00875a;
}

.runtime.on .runtime-dot {
  background: #00a870;
  box-shadow: 0 0 0 3px rgba(0, 168, 112, 0.12);
}
</style>
