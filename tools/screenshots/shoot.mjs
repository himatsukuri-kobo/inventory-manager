// 在庫・発注の管理ツールのスクリーンショットを撮る。
// 使い方: アプリを起動したまま `node shoot.mjs http://localhost:5232 ["発注点まであと少しの商品名" 使う数]`
//   ふつうは ./shoot-all.sh から呼ぶ（サンプルデータを入れ直して起動 → 撮影 → 停止）
// 出力先: demos/inventory-manager/docs/screenshots/（写真を使わない画面なので PNG）
import { chromium } from 'playwright';
import { mkdir } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const baseUrl = (process.argv[2] ?? 'http://localhost:5232').replace(/\/$/, '');
const crossName = process.argv[3] ?? '';          // 記録すると発注点を下回る商品（お知らせが出る様子を撮る）
const crossQty = Number(process.argv[4] ?? '1');
const outDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../docs/screenshots');
const admin = { email: 'admin@example.com', password: 'Demo-2026!' };
const staff = { email: 'staff@example.com', password: 'Demo-2026!' };

await mkdir(outDir, { recursive: true });
const browser = await chromium.launch({ args: ['--lang=ja-JP'] });

const shot = async (page, name, fullPage = true) => {
  await page.waitForTimeout(300);
  await page.screenshot({ path: path.join(outDir, name), fullPage });
  console.log(`saved ${name}`);
};

const login = async (page, who) => {
  await page.goto(`${baseUrl}/Account/Login`);
  await page.fill('#email', who.email);
  await page.fill('#password', who.password);
  await page.getByRole('button', { name: 'ログイン' }).click();
  await page.waitForURL((u) => !u.pathname.startsWith('/Account'));
};

// Blazor Server の画面がつながって、操作できるようになるまで待つ
const ready = async (page) => {
  await page.waitForLoadState('networkidle');
  await page.waitForFunction(() => window.Blazor !== undefined);
  await page.waitForTimeout(600);
};

// ---- ログイン画面 ----
const desktop = await browser.newContext({ viewport: { width: 1280, height: 860 }, deviceScaleFactor: 1, locale: 'ja-JP' });
const d = await desktop.newPage();
await d.goto(`${baseUrl}/Account/Login`);
await shot(d, '00-login.png', false);

// ---- 管理者（PC） ----
await login(d, admin);
await ready(d);
await shot(d, '01-dashboard.png');

await d.goto(`${baseUrl}/stock`);
await ready(d);
await shot(d, '02-stock-list.png');

// ---- スタッフ（タブレット 820×1180）: 入出庫を記録 ----
const tablet = await browser.newContext({ viewport: { width: 820, height: 1180 }, deviceScaleFactor: 2, isMobile: true, hasTouch: true, locale: 'ja-JP' });
const t = await tablet.newPage();
await login(t, staff);
await ready(t);
await t.getByRole('radio', { name: /出庫（使用）/ }).click();
await t.locator('.chip', { hasText: '乳製品・卵' }).click();
const tile = crossName ? t.locator('.tile', { hasText: crossName }).first() : t.locator('.tile:not(.tile-warn)').first();
await tile.click();
for (let i = 1; i < crossQty; i++) await t.getByRole('button', { name: '1つ増やす' }).click();
await t.fill('.memo', 'ランチの仕込み');
await shot(t, '03-movements-tablet.png', false);
await t.getByRole('button', { name: '記録する' }).click();
await t.locator('.alert').first().waitFor();
await t.waitForTimeout(500);
await shot(t, '04-movements-recorded.png', false);

// スタッフは管理者の画面を開けない
await t.goto(`${baseUrl}/orders/plan`);
await t.waitForLoadState('networkidle');
await shot(t, '05-staff-denied.png', false);

// ---- 発注リスト → 発注書 ----
await d.goto(`${baseUrl}/orders/plan`);
await ready(d);
await shot(d, '06-order-plan.png');

const firstCard = d.locator('.supplier-card').first();
await firstCard.getByRole('button', { name: '発注済みにして発注書を作る' }).click();
await d.waitForURL(/\/orders\/\d+\?placed=1/);
await ready(d);
await shot(d, '07-order-placed.png');
const orderId = d.url().match(/\/orders\/(\d+)/)[1];

const print = await desktop.newPage();
await print.goto(`${baseUrl}/orders/${orderId}/print`);
await print.waitForLoadState('networkidle');
await shot(print, '08-purchase-order-print.png');

// ---- 通知（送信箱・Slack のモック） ----
await d.goto(`${baseUrl}/notifications`);
await ready(d);
await shot(d, '09-notifications.png', false);
await d.goto(`${baseUrl}/notifications?tab=Email`);
await ready(d);
await shot(d, '10-notifications-mail.png', false);
await d.goto(`${baseUrl}/notifications?tab=Slack`);
await ready(d);
await shot(d, '11-notifications-slack.png', false);

// ---- 棚卸（タブレット） ----
const ta = await tablet.newPage();
await tablet.clearCookies();
await login(ta, admin);
await ta.goto(`${baseUrl}/stocktake?demo=1`);
await ready(ta);
await shot(ta, '12-stocktake-tablet.png', false);

// ---- 発注書の一覧 ----
await d.goto(`${baseUrl}/orders`);
await ready(d);
await shot(d, '13-orders.png', false);

await browser.close();
