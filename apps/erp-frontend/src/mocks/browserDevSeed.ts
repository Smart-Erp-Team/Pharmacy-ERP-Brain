/**
 * Pharmacy ERP — Extended Interactive Browser-Dev MSW Seed Data
 *
 * Loaded ONLY by `src/mocks/browser.ts` during interactive `npm run dev`
 * sessions (skipped in Vitest and Playwright `navigator.webdriver`) so manual
 * testing has rich searchable records across Branches, Employees, Products,
 * POS Catalog, and Sales Invoices without altering deterministic test counts.
 */

import type { Branch, Employee, Product, SalesInvoice } from '../types/api';
import { appendMockBranches, MOCK_BRANCH_IDS } from './branchHandlers';
import { appendMockEmployees } from './employeeHandlers';
import {
  appendMockProducts,
  MOCK_CATEGORY_IDS,
  MOCK_PRODUCT_IDS,
  MOCK_PRODUCT_UOM_IDS,
  ORGANIZATION_ID,
} from './productHandlers';
import { appendMockSalesData } from './salesHandlers';
import { MOCK_SALES_EMPLOYEE_IDS } from './salesSeed';

const SEED_TIMESTAMP = '2026-11-25T10:00:00+00:00';

const EXTRA_BRANCH_SPECS = [
  [
    '000000000101',
    'MED-MD',
    'MedCare - Maadi Medical Plaza',
    'Cairo',
    '14 Road 9, Maadi',
    '11728',
  ],
  [
    '000000000102',
    'MED-NC',
    'MedCare - Nasr City Hub',
    'Cairo',
    '88 Abbas El Akkad St',
    '11765',
  ],
  [
    '000000000103',
    'MED-ZMK',
    'MedCare - Zamalek Nile',
    'Cairo',
    '22 26th of July St',
    '11211',
  ],
  [
    '000000000104',
    'MED-HEL',
    'MedCare - Heliopolis Korba',
    'Cairo',
    '35 Baghdad St',
    '11341',
  ],
  [
    '000000000105',
    'MED-OCT',
    'MedCare - 6th of October Central',
    'Giza',
    '12 El Mehwar El Markazy',
    '12566',
  ],
  [
    '000000000106',
    'MED-SZ',
    'MedCare - Sheikh Zayed Plaza',
    'Giza',
    '9 Arkan Promenade',
    '12588',
  ],
  [
    '000000000107',
    'MED-MNS',
    'MedCare - Mansoura University',
    'Mansoura',
    '40 El Gomhouria St',
    '35511',
  ],
  [
    '000000000108',
    'MED-TNT',
    'MedCare - Tanta Station',
    'Tanta',
    '19 El Bahr St',
    '31511',
  ],
  [
    '000000000109',
    'MED-ASW',
    'MedCare - Aswan Corniche',
    'Aswan',
    '5 Corniche El Nil',
    '81511',
  ],
  [
    '000000000110',
    'MED-LUX',
    'MedCare - Luxor East Bank',
    'Luxor',
    '17 Television St',
    '85951',
  ],
  [
    '000000000111',
    'MED-ISM',
    'MedCare - Ismailia Lake',
    'Ismailia',
    '28 Sultan Hussein St',
    '41511',
  ],
  [
    '000000000112',
    'MED-SHM',
    'MedCare - Sharm El Sheikh Bay',
    'Sharm El Sheikh',
    '11 Peace Road',
    '46619',
  ],
] as const;

const EXTRA_BRANCHES: readonly Branch[] = EXTRA_BRANCH_SPECS.map(
  ([suffix, code, name, city, line1, postal]) => ({
    branch_id: `11111111-2222-4111-8111-${suffix}`,
    organization_id: ORGANIZATION_ID,
    branch_code: code,
    name,
    address: {
      line1,
      line2: null,
      city,
      region: `${city} Governorate`,
      postal_code: postal,
      country_code: 'EG',
    },
    is_active: true,
    created_at: '2026-02-01T09:00:00+00:00',
    updated_at: SEED_TIMESTAMP,
  })
);

const EXTRA_EMPLOYEE_SPECS = [
  [
    '000000000101',
    'EMP-101',
    'Ahmed Mansour',
    'Clinical Pharmacist',
    'Cairo',
    MOCK_BRANCH_IDS.DOWNTOWN,
  ],
  [
    '000000000102',
    'EMP-102',
    'Nourhan Tarek',
    'Shift Pharmacist',
    'Cairo',
    MOCK_BRANCH_IDS.DOWNTOWN,
  ],
  [
    '000000000103',
    'EMP-103',
    'Hossam El-Din',
    'POS Cashier',
    'Cairo',
    MOCK_BRANCH_IDS.DOWNTOWN,
  ],
  [
    '000000000104',
    'EMP-104',
    'Dina Samy',
    'Inventory Coordinator',
    'Alexandria',
    MOCK_BRANCH_IDS.ALEXANDRIA,
  ],
  [
    '000000000105',
    'EMP-105',
    'Tarek Mahmoud',
    'Branch Supervisor',
    'Alexandria',
    MOCK_BRANCH_IDS.ALEXANDRIA,
  ],
  [
    '000000000106',
    'EMP-106',
    'Yasmin Sherif',
    'Dispensing Pharmacist',
    'Cairo',
    MOCK_BRANCH_IDS.DOWNTOWN,
  ],
  [
    '000000000107',
    'EMP-107',
    'Mostafa Ibrahim',
    'Night Shift Pharmacist',
    'Alexandria',
    MOCK_BRANCH_IDS.ALEXANDRIA,
  ],
  [
    '000000000108',
    'EMP-108',
    'Rana Essam',
    'Senior Cashier',
    'Cairo',
    MOCK_BRANCH_IDS.DOWNTOWN,
  ],
  [
    '000000000109',
    'EMP-109',
    'Seif El-Islam',
    'Supply Assistant',
    'Giza',
    MOCK_BRANCH_IDS.DOWNTOWN,
  ],
  [
    '000000000110',
    'EMP-110',
    'Mariam Waleed',
    'Quality Pharmacist',
    'Cairo',
    MOCK_BRANCH_IDS.DOWNTOWN,
  ],
  [
    '000000000111',
    'EMP-111',
    'Ziad Ashraf',
    'POS Cashier',
    'Alexandria',
    MOCK_BRANCH_IDS.ALEXANDRIA,
  ],
  [
    '000000000112',
    'EMP-112',
    'Farida Hany',
    'Customer Care Pharmacist',
    'Cairo',
    MOCK_BRANCH_IDS.DOWNTOWN,
  ],
] as const;

const EXTRA_EMPLOYEES: readonly Employee[] = EXTRA_EMPLOYEE_SPECS.map(
  ([suffix, empNo, fullName, jobTitle, city, branchId], index) => {
    const emailHandle = fullName.toLowerCase().replace(/[^a-z]+/g, '.');
    return {
      employee_id: `11111111-3333-4111-8111-${suffix}`,
      organization_id: ORGANIZATION_ID,
      branch_id: branchId,
      employee_no: empNo,
      full_name: fullName,
      email: `${emailHandle}@medcare.test`,
      phone: `+20 100 ${String(210 + index)} ${String(4100 + index * 17)}`,
      job_title: jobTitle,
      address: {
        line1: `${String(12 + index)} El Nile Street`,
        line2: null,
        city,
        region: `${city} Governorate`,
        postal_code: '11511',
        country_code: 'EG',
      },
      hired_on: `2025-${String((index % 9) + 1).padStart(2, '0')}-12`,
      is_active: true,
      created_at: '2025-05-10T09:00:00.000Z',
      updated_at: SEED_TIMESTAMP,
    };
  }
);

interface ExtraProductSpec {
  suffix: string;
  categoryId: string;
  sku: string;
  barcode: string;
  name: string;
  genericName: string;
  brandName: string;
  baseUom: string;
  baseLabel: string;
  basePrice: number;
  boxFactor: number;
  boxPrice: number;
  taxRate: number;
  lotTracked: boolean;
}

const EXTRA_PRODUCT_SPECS: readonly ExtraProductSpec[] = [
  {
    suffix: '000000000101',
    categoryId: MOCK_CATEGORY_IDS.ANALGESICS,
    sku: 'MED-CON-005',
    barcode: '6221001000101',
    name: 'Concor 5mg Tablets',
    genericName: 'Bisoprolol Fumarate 5mg',
    brandName: 'Merck',
    baseUom: 'TAB',
    baseLabel: 'Tablet',
    basePrice: 3.2,
    boxFactor: 30,
    boxPrice: 87,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000102',
    categoryId: MOCK_CATEGORY_IDS.ANALGESICS,
    sku: 'MED-CAT-050',
    barcode: '6221001000102',
    name: 'Cataflam 50mg Tablets',
    genericName: 'Diclofenac Potassium 50mg',
    brandName: 'Novartis',
    baseUom: 'TAB',
    baseLabel: 'Tablet',
    basePrice: 3.4,
    boxFactor: 20,
    boxPrice: 64,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000103',
    categoryId: MOCK_CATEGORY_IDS.ANTIBIOTICS,
    sku: 'MED-ZIT-500',
    barcode: '6221001000103',
    name: 'Zithromax 500mg Film-Coated Tablets',
    genericName: 'Azithromycin 500mg',
    brandName: 'Pfizer',
    baseUom: 'TAB',
    baseLabel: 'Tablet',
    basePrice: 35,
    boxFactor: 3,
    boxPrice: 105,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000104',
    categoryId: MOCK_CATEGORY_IDS.PENICILLINS,
    sku: 'MED-HIB-1000',
    barcode: '6221001000104',
    name: 'Hibiotic 1g Tablets',
    genericName: 'Amoxicillin + Clavulanic Acid 1g',
    brandName: 'Amoun',
    baseUom: 'TAB',
    baseLabel: 'Tablet',
    basePrice: 7.5,
    boxFactor: 16,
    boxPrice: 112,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000105',
    categoryId: MOCK_CATEGORY_IDS.ANALGESICS,
    sku: 'MED-BRU-400',
    barcode: '6221001000105',
    name: 'Brufen 400mg Tablets',
    genericName: 'Ibuprofen 400mg',
    brandName: 'Abbott',
    baseUom: 'TAB',
    baseLabel: 'Tablet',
    basePrice: 2.1,
    boxFactor: 30,
    boxPrice: 58,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000106',
    categoryId: MOCK_CATEGORY_IDS.ANALGESICS,
    sku: 'MED-VLT-050',
    barcode: '6221001000106',
    name: 'Voltaren Emulgel 50g',
    genericName: 'Diclofenac Diethylamine 1%',
    brandName: 'GSK',
    baseUom: 'TUBE',
    baseLabel: 'Tube',
    basePrice: 92,
    boxFactor: 1,
    boxPrice: 92,
    taxRate: 0.14,
    lotTracked: true,
  },
  {
    suffix: '000000000107',
    categoryId: MOCK_CATEGORY_IDS.ANALGESICS,
    sku: 'MED-NEX-040',
    barcode: '6221001000107',
    name: 'Nexium 40mg Gastro-Resistant Tablets',
    genericName: 'Esomeprazole 40mg',
    brandName: 'AstraZeneca',
    baseUom: 'TAB',
    baseLabel: 'Tablet',
    basePrice: 14.5,
    boxFactor: 14,
    boxPrice: 196,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000108',
    categoryId: MOCK_CATEGORY_IDS.VITAMINS,
    sku: 'MED-CEN-030',
    barcode: '6221001000108',
    name: 'Centrum Adults Multivitamin',
    genericName: 'Multivitamins & Minerals',
    brandName: 'Haleon',
    baseUom: 'BOTTLE',
    baseLabel: 'Bottle (30 tabs)',
    basePrice: 340,
    boxFactor: 1,
    boxPrice: 340,
    taxRate: 0.14,
    lotTracked: true,
  },
  {
    suffix: '000000000109',
    categoryId: MOCK_CATEGORY_IDS.VITAMINS,
    sku: 'MED-OMG-1000',
    barcode: '6221001000109',
    name: 'Omega-3 Plus Soft Gelatin Capsules',
    genericName: 'Fish Oil 1000mg + Wheat Germ Oil',
    brandName: 'SEDICO',
    baseUom: 'CAP',
    baseLabel: 'Capsule',
    basePrice: 3.1,
    boxFactor: 30,
    boxPrice: 88,
    taxRate: 0.14,
    lotTracked: true,
  },
  {
    suffix: '000000000110',
    categoryId: MOCK_CATEGORY_IDS.ANALGESICS,
    sku: 'MED-VEN-100I',
    barcode: '6221001000110',
    name: 'Ventolin Evohaler 100mcg',
    genericName: 'Salbutamol 100mcg',
    brandName: 'GSK',
    baseUom: 'INH',
    baseLabel: 'Inhaler',
    basePrice: 82,
    boxFactor: 1,
    boxPrice: 82,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000111',
    categoryId: MOCK_CATEGORY_IDS.ANALGESICS,
    sku: 'MED-ZYR-010',
    barcode: '6221001000111',
    name: 'Zyrtec 10mg Antihistamine Tablets',
    genericName: 'Cetirizine Dihydrochloride 10mg',
    brandName: 'UCB',
    baseUom: 'TAB',
    baseLabel: 'Tablet',
    basePrice: 3.8,
    boxFactor: 20,
    boxPrice: 70,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000112',
    categoryId: MOCK_CATEGORY_IDS.ANALGESICS,
    sku: 'MED-LIP-020',
    barcode: '6221001000112',
    name: 'Lipitor 20mg Tablets',
    genericName: 'Atorvastatin 20mg',
    brandName: 'Pfizer',
    baseUom: 'TAB',
    baseLabel: 'Tablet',
    basePrice: 9.5,
    boxFactor: 28,
    boxPrice: 252,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000113',
    categoryId: MOCK_CATEGORY_IDS.ANALGESICS,
    sku: 'MED-GLU-1000',
    barcode: '6221001000113',
    name: 'Glucophage 1000mg XR Tablets',
    genericName: 'Metformin HCl 1000mg',
    brandName: 'Merck',
    baseUom: 'TAB',
    baseLabel: 'Tablet',
    basePrice: 2.9,
    boxFactor: 30,
    boxPrice: 81,
    taxRate: 0,
    lotTracked: true,
  },
  {
    suffix: '000000000114',
    categoryId: MOCK_CATEGORY_IDS.VITAMINS,
    sku: 'MED-OMR-M3BP',
    barcode: '6221001000114',
    name: 'Omron M3 Comfort Blood Pressure Monitor',
    genericName: 'Automatic Upper Arm BP Monitor',
    brandName: 'Omron',
    baseUom: 'UNIT',
    baseLabel: 'Unit',
    basePrice: 2890,
    boxFactor: 1,
    boxPrice: 2890,
    taxRate: 0.14,
    lotTracked: false,
  },
  {
    suffix: '000000000115',
    categoryId: MOCK_CATEGORY_IDS.VITAMINS,
    sku: 'MED-ACC-STRP',
    barcode: '6221001000115',
    name: 'Accu-Chek Instant Glucose Test Strips',
    genericName: 'Blood Glucose Test Strips',
    brandName: 'Roche',
    baseUom: 'STRIP',
    baseLabel: 'Strip',
    basePrice: 9,
    boxFactor: 50,
    boxPrice: 410,
    taxRate: 0.14,
    lotTracked: true,
  },
];

const EXTRA_PRODUCTS: readonly Product[] = EXTRA_PRODUCT_SPECS.map((spec) => {
  const productId = `11111111-6666-4111-8111-${spec.suffix}`;
  const baseUom = {
    product_uom_id: `11111111-7777-4111-8111-${spec.suffix}`,
    product_id: productId,
    uom_code: spec.baseUom,
    display_name: spec.baseLabel,
    conversion_to_base: 1,
    sale_unit_price: spec.basePrice,
    is_base: true,
    is_sellable: true,
    is_purchasable: spec.boxFactor === 1,
    is_active: true,
    updated_at: SEED_TIMESTAMP,
  };
  const uoms =
    spec.boxFactor > 1
      ? [
          baseUom,
          {
            product_uom_id: `11111111-7778-4111-8111-${spec.suffix}`,
            product_id: productId,
            uom_code: 'BOX',
            display_name: `Box of ${String(spec.boxFactor)}`,
            conversion_to_base: spec.boxFactor,
            sale_unit_price: spec.boxPrice,
            is_base: false,
            is_sellable: true,
            is_purchasable: true,
            is_active: true,
            updated_at: SEED_TIMESTAMP,
          },
        ]
      : [baseUom];

  return {
    product_id: productId,
    organization_id: ORGANIZATION_ID,
    category_id: spec.categoryId,
    sku: spec.sku,
    barcode: spec.barcode,
    name: spec.name,
    generic_name: spec.genericName,
    brand_name: spec.brandName,
    base_uom_code: spec.baseUom,
    tax_rate: spec.taxRate,
    image_url: null,
    lot_tracking_required: spec.lotTracked,
    expiry_alert_days: spec.lotTracked ? 60 : 0,
    is_active: true,
    uoms,
    created_at: '2026-02-10T09:00:00+00:00',
    updated_at: SEED_TIMESTAMP,
  };
});

const EXTRA_INVOICES: readonly SalesInvoice[] = Array.from(
  { length: 12 },
  (_, index) => {
    const seq = 101 + index;
    const isAlex = index >= 8;
    const branchId = isAlex
      ? MOCK_BRANCH_IDS.ALEXANDRIA
      : MOCK_BRANCH_IDS.DOWNTOWN;
    const branchTag = isAlex ? 'MED-ALX' : 'MED-DT';
    const suffix = String(seq).padStart(12, '0');
    const qty = (index % 3) + 1;
    const lineTotal = Number((138 * qty).toFixed(2));
    const tendered = Math.ceil(lineTotal / 50) * 50;
    const issuedAt = new Date(
      Date.now() - (index + 1) * 6 * 60 * 60 * 1000
    ).toISOString();

    return {
      invoice_id: `22222222-3000-4222-8222-${suffix}`,
      organization_id: ORGANIZATION_ID,
      branch_id: branchId,
      sales_order_id: `22222222-1000-4222-8222-${suffix}`,
      invoice_no: `INV-${branchTag}-${String(seq).padStart(4, '0')}`,
      status: 'ISSUED',
      currency_code: 'EGP',
      subtotal: lineTotal,
      discount_total: 0,
      tax_total: 0,
      grand_total: lineTotal,
      paid_amount: lineTotal,
      refunded_amount: 0,
      payment_status: 'PAID',
      issued_at: issuedAt,
      lines: [
        {
          invoice_line_id: `22222222-4000-4222-8222-${suffix}`,
          source_order_line_id: `22222222-2000-4222-8222-${suffix}`,
          product_id: MOCK_PRODUCT_IDS.AUGMENTIN_1G,
          product_sku: 'MED-AUG-1000',
          product_name: 'Augmentin 1g Film-Coated Tablets',
          product_uom_id: MOCK_PRODUCT_UOM_IDS.AUGMENTIN_BOX,
          uom_code: 'BOX',
          entered_qty: qty,
          conversion_snapshot: 14,
          quantity_base: 14 * qty,
          unit_price_snapshot: 138,
          discount_amount: 0,
          tax_rate_snapshot: 0,
          tax_amount: 0,
          net_amount: lineTotal,
          line_total: lineTotal,
          unit_cost_snapshot: 7.2,
        },
      ],
      payments: [
        {
          payment_id: `22222222-5000-4222-8222-${suffix}`,
          received_by_employee_id: MOCK_SALES_EMPLOYEE_IDS.CASHIER_YOUSSEF,
          received_by_employee_name: 'Youssef Adel',
          amount_due: lineTotal,
          cash_tendered_amount: tendered,
          change_amount: Number((tendered - lineTotal).toFixed(2)),
          method: 'CASH',
          paid_at: issuedAt,
          note: 'Dev seed cash invoice',
        },
      ],
      refunds: [],
    };
  }
);

let browserDevSeeded = false;

export function seedBrowserDevMockData(): void {
  if (browserDevSeeded) {
    return;
  }
  browserDevSeeded = true;
  appendMockBranches(EXTRA_BRANCHES);
  appendMockEmployees(EXTRA_EMPLOYEES);
  appendMockProducts(EXTRA_PRODUCTS);
  appendMockSalesData({
    products: EXTRA_PRODUCTS,
    invoices: EXTRA_INVOICES,
  });
}
