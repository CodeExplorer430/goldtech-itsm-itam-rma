import { loginAs, saveScreenshot, signOut } from "./helpers.mjs";

export async function runAssetsRmaReportsFlows({ page, baseUrl, screenshotsDir }) {
  // -------------------------------------------------------------
  // Flow 10: ITAM Asset Registration, 64-Hex QR Label & Technical Report (AssetAdmin)
  // -------------------------------------------------------------
  console.log("\n[Test 10] AssetAdmin ITAM register, QR labels & AssetDetail technical report");
  await signOut(page);
  await loginAs(page, "anna.assetadmin", "AssetAdminPass123!");

  await page.goto(`${baseUrl}/assets/new`);
  await page.waitForSelector('h1:has-text("Register Internal IT Asset")');
  await page.fill("#asset-description-input", "Dell Latitude 5440 Logistics Scanner Host");
  await page.fill("#asset-location-input", "Lab Bay 2");
  await page.fill("#asset-specifications-input", "Intel Core i5, 16GB RAM, 512GB NVMe");

  const [assetCreateResp] = await Promise.all([
    page.waitForResponse((res) => res.url().includes("/api/v1/assets") && res.request().method() === "POST"),
    page.click('button[type="submit"]'),
  ]);
  if (assetCreateResp.status() !== 201 && assetCreateResp.status() !== 200) {
    throw new Error(`Asset registration failed with HTTP ${assetCreateResp.status()}`);
  }
  const createdAsset = await assetCreateResp.json();
  if (!createdAsset.serviceTag || !/^[0-9a-fA-F]{64}$/.test(createdAsset.qrToken || "")) {
    throw new Error(`Expected server-issued serviceTag and 64-hex qrToken, got ${createdAsset.serviceTag} / ${createdAsset.qrToken}`);
  }
  console.log(`✓ Registered asset ${createdAsset.serviceTag} with 64-hex qrToken`);

  await page.waitForURL(`**/assets/${createdAsset.id}`);
  await page.waitForSelector(`text=${createdAsset.serviceTag}`);
  await saveScreenshot(page, screenshotsDir, "08-asset-detail-qr.png");

  await page.goto(`${baseUrl}/assets/labels`);
  await page.waitForSelector(`text=${createdAsset.serviceTag}`, { timeout: 8000 });
  console.log("✓ Live QR Label Sheet rendered registered asset without static fixtures");

  // -------------------------------------------------------------
  // Flow 11: Customer RMA Intake & Service Report (ServiceStaff)
  // -------------------------------------------------------------
  console.log("\n[Test 11] ServiceStaff RMA Intake & Printable Service Report");
  await signOut(page);
  await loginAs(page, "carlos.servicestaff", "ServiceStaffPass123!");

  await page.goto(`${baseUrl}/rma/new`);
  await page.waitForSelector('h1:has-text("Customer Product RMA Intake")');
  await page.fill("#customer-reference-input", "RETAIL-CUST-2026-09");
  await page.fill("#product-model-input", "Epson TM-T82III Thermal Printer");
  await page.fill("#product-serial-input", "EP-TM82-99102");
  await page.fill("#intake-condition-input", "Light housing scuff; power adapter included");
  await page.fill("#reported-issue-input", "Auto-cutter jams intermittently after 20 receipts");

  const [rmaCreateResp] = await Promise.all([
    page.waitForResponse((res) => res.url().includes("/api/v1/product-service-cases") && res.request().method() === "POST"),
    page.click('button[type="submit"]'),
  ]);
  if (rmaCreateResp.status() !== 201 && rmaCreateResp.status() !== 200) {
    throw new Error(`RMA intake failed with HTTP ${rmaCreateResp.status()}`);
  }
  const createdRma = await rmaCreateResp.json();
  console.log(`✓ Registered RMA ${createdRma.rma?.reference} (Case #${createdRma.case?.number})`);

  await page.waitForURL(`**/rma/release/${createdRma.case.id}`);
  await page.waitForSelector(`text=${createdRma.rma.reference}`);
  await saveScreenshot(page, screenshotsDir, "09-rma-case-report.png");

  // -------------------------------------------------------------
  // Flow 12: Executive Summary Paginated Metrics
  // -------------------------------------------------------------
  console.log("\n[Test 12] Verify Executive Summary report renders");
  await page.goto(`${baseUrl}/reports`);
  await page.waitForSelector('h1:has-text("Operational Service Metrics")');
  await saveScreenshot(page, screenshotsDir, "10-executive-summary.png");
}
