import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';

export default defineConfig({
  site: 'https://matsuvr.github.io',
  base: '/AvaAvaDance/',
  integrations: [starlight({
    title: {
      ja: 'AvaAvaDance 操作マニュアル',
      en: 'AvaAvaDance User Guide',
      'zh-CN': 'AvaAvaDance 使用手册',
      'zh-TW': 'AvaAvaDance 使用手冊',
      ko: 'AvaAvaDance 사용 설명서',
      es: 'Manual de AvaAvaDance',
      fr: 'Guide AvaAvaDance',
      de: 'AvaAvaDance-Handbuch',
      ar: 'دليل AvaAvaDance',
      ru: 'Руководство AvaAvaDance',
    },
    favicon: '/favicon.svg',
    head: [
      { tag: 'link', attrs: { rel: 'icon', href: '/AvaAvaDance/favicon.ico', sizes: 'any' } },
      { tag: 'link', attrs: { rel: 'icon', type: 'image/png', sizes: '32x32', href: '/AvaAvaDance/favicon-32x32.png' } },
      { tag: 'link', attrs: { rel: 'icon', type: 'image/png', sizes: '16x16', href: '/AvaAvaDance/favicon-16x16.png' } },
      { tag: 'link', attrs: { rel: 'apple-touch-icon', sizes: '180x180', href: '/AvaAvaDance/apple-touch-icon.png' } },
    ],
    components: { PageFrame: './src/components/PageFrame.astro' },
    customCss: ['./src/rtl.css'],
    defaultLocale: 'root',
    locales: {
      root: { label: '日本語', lang: 'ja' },
      'zh-cn': { label: '简体中文', lang: 'zh-CN' },
      'zh-tw': { label: '繁體中文', lang: 'zh-TW' },
      ko: { label: '한국어', lang: 'ko' },
      en: { label: 'English', lang: 'en' },
      es: { label: 'Español', lang: 'es' },
      fr: { label: 'Français', lang: 'fr' },
      de: { label: 'Deutsch', lang: 'de' },
      ar: { label: 'العربية', lang: 'ar', dir: 'rtl' },
      ru: { label: 'Русский', lang: 'ru' },
    },
    sidebar: [
      {
        label: 'はじめに',
        translations: {
          'zh-CN': '入门', 'zh-TW': '入門', ko: '시작하기', en: 'Getting started',
          es: 'Primeros pasos', fr: 'Prise en main', de: 'Erste Schritte', ar: 'البدء', ru: 'Начало работы',
        },
        items: [{ slug: '' }, 'workspace', 'animation', 'capture', 'output'],
      },
      {
        label: 'メニューから探す',
        translations: {
          'zh-CN': '菜单指南', 'zh-TW': '選單指南', ko: '메뉴 안내', en: 'Menus',
          es: 'Menús', fr: 'Menus', de: 'Menüs', ar: 'القوائم', ru: 'Меню',
        },
        items: ['files', 'editing', 'rigging', 'display', 'performance', 'physics', 'plugins', 'windows'],
      },
      {
        label: '操作を調べる',
        translations: {
          'zh-CN': '操作参考', 'zh-TW': '操作參考', ko: '조작 참고', en: 'Reference',
          es: 'Referencia', fr: 'Référence', de: 'Referenz', ar: 'مرجع الاستخدام', ru: 'Справочник',
        },
        items: ['layers', 'keys', 'integration'],
      },
    ],
  })],
});
