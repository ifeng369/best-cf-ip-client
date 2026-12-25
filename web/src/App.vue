<script setup lang="ts">
import { nextTick, onMounted } from 'vue';
import SideNav from '@/components/SideNav.vue';
import TitleBar from '@/components/TitleBar.vue';
import LogDrawer from '@/components/LogDrawer.vue';
import IpsView from '@/views/IpsView.vue';
import SettingsView from '@/views/SettingsView.vue';
import AboutView from '@/views/AboutView.vue';
import { initApp, state } from '@/stores/app';

function hideBoot() {
  const boot = document.getElementById('boot');
  if (!boot) return;
  boot.classList.add('boot-hide');
  window.setTimeout(() => boot.remove(), 220);
}

onMounted(() => {
  void initApp();
  nextTick(() =>
    requestAnimationFrame(() =>
      requestAnimationFrame(() => {
        hideBoot();
      })
    )
  );
});
</script>

<template>
  <div class="app-shell">
    <SideNav />
    <div class="main-col">
      <TitleBar />
      <div class="page-area">
        <div class="view-wrap">
          <IpsView v-if="state.page === 'ips'" />
          <SettingsView v-else-if="state.page === 'settings'" />
          <AboutView v-else />
        </div>
      </div>
    </div>
    <LogDrawer />
  </div>
</template>
