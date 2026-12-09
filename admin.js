(function () {
  'use strict';

  var state = {
    csrfToken: '',
    overview: null
  };

  function el(tag, attrs, children) {
    var node = document.createElement(tag);
    if (attrs) {
      Object.keys(attrs).forEach(function (k) {
        if (k === 'class') node.className = attrs[k];
        else if (k === 'text') node.textContent = attrs[k];
        else if (k === 'value') node.value = attrs[k];
        else if (k.indexOf('on') === 0) node.addEventListener(k.slice(2).toLowerCase(), attrs[k]);
        else node.setAttribute(k, attrs[k]);
      });
    }
    if (children) {
      (Array.isArray(children) ? children : [children]).forEach(function (c) {
        if (c === null || c === undefined) return;
        node.appendChild(typeof c === 'string' ? document.createTextNode(c) : c);
      });
    }
    return node;
  }

  function clear(node) {
    while (node.firstChild) node.removeChild(node.firstChild);
  }

  function showToast(msg) {
    var t = document.getElementById('toast');
    t.textContent = msg;
    t.classList.add('show');
    setTimeout(function () { t.classList.remove('show'); }, 2800);
  }

  function apiFetch(url, options) {
    options = options || {};
    options.headers = options.headers || {};
    options.credentials = 'same-origin';
    if (state.csrfToken && options.method && options.method !== 'GET') {
      options.headers['X-CSRF-Token'] = state.csrfToken;
    }
    return fetch(url, options).then(function (r) {
      return r.json().then(function (d) {
        return { ok: r.ok, status: r.status, data: d };
      });
    });
  }

  function checkSession() {
    apiFetch('/api/auth/session').then(function (res) {
      if (res.data && res.data.authenticated) {
        state.csrfToken = res.data.csrfToken || '';
        showDashboard(res.data.mustChangePassword);
      } else {
        showLogin();
      }
    });
  }

  function showLogin() {
    document.getElementById('login-view').style.display = 'block';
    document.getElementById('dashboard-view').style.display = 'none';
    document.getElementById('btn-logout').style.display = 'none';
  }

  function showDashboard(mustChange) {
    document.getElementById('login-view').style.display = 'none';
    document.getElementById('dashboard-view').style.display = 'block';
    document.getElementById('btn-logout').style.display = 'inline-flex';
    document.getElementById('must-change-banner').style.display = mustChange ? 'block' : 'none';
    loadOverview();
  }

  function loadOverview() {
    apiFetch('/api/admin/overview').then(function (res) {
      if (!res.ok) {
        if (res.status === 401) showLogin();
        return;
      }
      state.overview = res.data;
      document.getElementById('must-change-banner').style.display = res.data.mustChangePassword ? 'block' : 'none';
      renderStats();
      renderProductsTable();
      renderOrdersTable();
      renderSettingsForm();
      renderAuditTable();
    });
  }

  function renderStats() {
    var st = state.overview.stats || {};
    var grid = document.getElementById('stats-grid');
    clear(grid);
    var cards = [
      { label: 'إجمالي المبيعات', val: Number(st.totalRevenue || 0).toLocaleString('ar-EG') + ' ج.م' },
      { label: 'طلبات جديدة', val: String(st.newOrdersCount || 0) },
      { label: 'تحويلات محفظة بانتظار المراجعة', val: String(st.pendingWalletCount || 0) },
      { label: 'الموديلات المتاحة', val: String(st.totalProducts || 0) },
      { label: 'شحنات أرامكس الصادرة', val: String(st.shippedCount || 0) }
    ];
    cards.forEach(function (c) {
      grid.appendChild(el('div', { class: 'stat-card' }, [
        el('div', { class: 'stat-label', text: c.label }),
        el('div', { class: 'stat-value', text: c.val })
      ]));
    });
  }

  function renderProductsTable() {
    var tbody = document.getElementById('products-tbody');
    clear(tbody);
    (state.overview.products || []).forEach(function (p) {
      var priceIn = el('input', { class: 'input inline-num', type: 'number', min: '1', step: '0.5', value: String(p.Price) });
      var saleIn = el('input', { class: 'input inline-num', type: 'number', min: '0', step: '0.5', value: String(p.SalePrice || 0) });
      var stockIn = el('input', { class: 'input inline-num', type: 'number', min: '0', value: String(p.Stock) });

      var savePriceBtn = el('button', {
        class: 'btn btn-gold btn-sm',
        text: 'حفظ السعر',
        onClick: function () {
          apiFetch('/api/admin/products/' + encodeURIComponent(p.Id) + '/price', {
            method: 'PATCH',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
              price: parseFloat(priceIn.value),
              salePrice: parseFloat(saleIn.value) || 0,
              stock: parseInt(stockIn.value, 10) || 0
            })
          }).then(function (r) {
            if (!r.ok) { showToast(r.data.error || 'خطأ'); return; }
            showToast('تم تحديث سعر ومخزون ' + p.Name);
            loadOverview();
          });
        }
      });

      var editBtn = el('button', {
        class: 'btn btn-outline btn-sm',
        text: 'تعديل',
        onClick: function () { openProductEditor(p); }
      });

      var delBtn = el('button', {
        class: 'btn btn-danger btn-sm',
        text: 'حذف',
        onClick: function () {
          if (!confirm('هل تريد حذف الموديل "' + p.Name + '"؟')) return;
          apiFetch('/api/admin/products/' + encodeURIComponent(p.Id), { method: 'DELETE' }).then(function (r) {
            if (r.ok) {
              showToast('تم حذف الموديل');
              loadOverview();
            }
          });
        }
      });

      var tr = el('tr', {}, [
        el('td', {}, [
          el('div', { style: 'display:flex; align-items:center; gap:10px;' }, [
            el('img', { src: p.ImageUrl || '/assets/model-hoodie.svg', alt: p.Name, style: 'width:44px; height:48px; object-fit:cover; border-radius:8px;' }),
            el('div', {}, [
              el('div', { style: 'font-weight:800;', text: p.Name }),
              el('div', { style: 'font-size:0.78rem; color:var(--ink-muted);', text: p.Id })
            ])
          ])
        ]),
        el('td', { text: p.Category }),
        el('td', {}, [priceIn]),
        el('td', {}, [saleIn]),
        el('td', {}, [stockIn]),
        el('td', {}, [
          el('span', { class: 'status-badge ' + (p.Active ? 'st-delivered' : 'st-cancelled'), text: p.Active ? 'ظاهر' : 'مخفي' })
        ]),
        el('td', {}, [
          el('div', { style: 'display:flex; gap:6px; flex-wrap:wrap;' }, [savePriceBtn, editBtn, delBtn])
        ])
      ]);
      tbody.appendChild(tr);
    });
  }

  function renderOrdersTable() {
    var tbody = document.getElementById('orders-tbody');
    clear(tbody);
    var orders = state.overview.orders || [];
    if (orders.length === 0) {
      tbody.appendChild(el('tr', {}, [
        el('td', { colspan: '7', style: 'text-align:center; padding:24px; color:var(--ink-muted);', text: 'لا توجد طلبات حتى الآن.' })
      ]));
      return;
    }

    orders.forEach(function (o) {
      var itemsSummary = (o.Items || []).map(function (it) {
        return it.ProductName + ' (' + it.Size + '/' + it.Color + ' × ' + it.Quantity + ')';
      }).join('، ');

      var payCell = el('td', {}, [
        el('div', { style: 'font-weight:800;', text: o.PaymentMethod === 'wallet' ? (o.WalletProvider || 'محفظة') : 'دفع عند الاستلام' }),
        o.PaymentMethod === 'wallet' ? el('div', { style: 'font-size:0.78rem;', text: 'من: ' + o.WalletSenderNumber + ' | مرجع: ' + o.WalletTxRef }) : null,
        o.WalletReceiptUrl ? el('a', { href: o.WalletReceiptUrl, target: '_blank', style: 'font-size:0.78rem; color:var(--gold-dark); font-weight:800;', text: 'عرض إيصال التحويل' }) : null,
        el('div', { style: 'margin-top:6px; display:flex; gap:5px; flex-wrap:wrap;' }, [
          el('span', { class: 'status-badge st-' + o.PaymentStatus, text: o.PaymentStatus }),
          o.PaymentMethod === 'wallet' && o.PaymentStatus !== 'paid' ? el('button', {
            class: 'btn btn-success btn-sm',
            text: 'تأكيد التحويل',
            onClick: function () { updateOrder(o.OrderCode, { paymentStatus: 'paid', orderStatus: o.OrderStatus === 'new' ? 'confirmed' : o.OrderStatus }); }
          }) : null
        ])
      ]);

      var shipCell = el('td', {}, [
        o.TrackingNumber
          ? el('div', {}, [
              el('div', { style: 'font-weight:800; color:var(--success);', text: o.TrackingNumber }),
              el('div', { style: 'font-size:0.76rem; color:var(--ink-muted);', text: o.AramexMode === 'live' ? 'Aramex Live' : 'Aramex Sandbox' })
            ])
          : el('button', {
              class: 'btn btn-primary btn-sm',
              text: 'شحن عبر أرامكس',
              onClick: function () {
                apiFetch('/api/admin/orders/' + encodeURIComponent(o.OrderCode) + '/ship-aramex', { method: 'POST' })
                  .then(function (r) {
                    if (!r.ok) { showToast(r.data.error || 'فشل الشحن'); return; }
                    showToast(r.data.message || 'تم الشحن');
                    loadOverview();
                  });
              }
            })
      ]);

      var statusSel = el('select', { class: 'select', style: 'min-width:130px;' });
      [
        ['new', 'طلب جديد'],
        ['confirmed', 'تم التأكيد'],
        ['shipped', 'تم التسليم لأرامكس'],
        ['in_transit', 'في الطريق'],
        ['delivered', 'تم التوصيل'],
        ['cancelled', 'ملغى']
      ].forEach(function (pair) {
        var opt = el('option', { value: pair[0], text: pair[1] });
        if (o.OrderStatus === pair[0]) opt.selected = true;
        statusSel.appendChild(opt);
      });
      statusSel.addEventListener('change', function () {
        updateOrder(o.OrderCode, { orderStatus: statusSel.value });
      });

      tbody.appendChild(el('tr', {}, [
        el('td', {}, [el('strong', { text: o.OrderCode }), el('div', { style: 'font-size:0.75rem; color:var(--ink-muted);', text: (o.CreatedAt || '').slice(0, 10) })]),
        el('td', {}, [
          el('div', { style: 'font-weight:800;', text: o.CustomerName }),
          el('div', { style: 'font-size:0.8rem;', text: o.Phone }),
          el('div', { style: 'font-size:0.78rem; color:var(--ink-muted);', text: o.Governorate + ' - ' + o.City + ' - ' + o.Address })
        ]),
        el('td', { style: 'max-width:220px; font-size:0.84rem;', text: itemsSummary }),
        el('td', {}, [el('strong', { text: Number(o.Total).toLocaleString('ar-EG') + ' ج.م' })]),
        payCell,
        shipCell,
        el('td', {}, [statusSel])
      ]));
    });
  }

  function updateOrder(code, body) {
    apiFetch('/api/admin/orders/' + encodeURIComponent(code), {
      method: 'PATCH',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body)
    }).then(function (r) {
      if (!r.ok) { showToast(r.data.error || 'خطأ'); return; }
      showToast('تم تحديث حالة الطلب ' + code);
      loadOverview();
    });
  }

  function renderSettingsForm() {
    var s = state.overview.settings || {};
    document.getElementById('st-name').value = s.storeName || '';
    document.getElementById('st-phone').value = s.supportPhone || '';
    document.getElementById('st-tagline').value = s.storeTagline || '';
    document.getElementById('st-cod-enabled').value = String(Boolean(s.codEnabled));
    document.getElementById('st-cod-fee').value = String(s.codExtraFee || 0);

    var wEd = document.getElementById('wallets-editor');
    clear(wEd);
    (s.wallets || []).forEach(function (w, idx) {
      wEd.appendChild(el('div', { class: 'form-grid wallet-row', style: 'border:1px solid var(--border); padding:12px; border-radius:12px;' }, [
        el('div', { class: 'form-group' }, [
          el('label', { class: 'form-label', text: 'مزود المحفظة #' + (idx + 1) }),
          el('input', { class: 'input w-provider', type: 'text', value: w.Provider })
        ]),
        el('div', { class: 'form-group' }, [
          el('label', { class: 'form-label', text: 'رقم المحفظة الخاص بك' }),
          el('input', { class: 'input w-number', type: 'text', value: w.Number })
        ]),
        el('div', { class: 'form-group' }, [
          el('label', { class: 'form-label', text: 'الاسم الظاهر' }),
          el('input', { class: 'input w-holder', type: 'text', value: w.HolderName || '' })
        ]),
        el('div', { class: 'form-group' }, [
          el('label', { class: 'form-label', text: 'الحالة' }),
          (function () {
            var sel = el('select', { class: 'select w-enabled' });
            var o1 = el('option', { value: 'true', text: 'مفعلة' });
            var o2 = el('option', { value: 'false', text: 'معطلة' });
            if (w.Enabled) o1.selected = true; else o2.selected = true;
            sel.appendChild(o1); sel.appendChild(o2);
            return sel;
          })()
        ]),
        el('div', { class: 'form-group full' }, [
          el('label', { class: 'form-label', text: 'تعليمات التحويل للعميل' }),
          el('input', { class: 'input w-inst', type: 'text', value: w.Instructions || '' })
        ])
      ]));
    });

    var gEd = document.getElementById('govs-editor');
    clear(gEd);
    (s.governorates || []).forEach(function (g) {
      gEd.appendChild(el('div', { class: 'form-grid gov-row', style: 'grid-template-columns: 1.4fr 0.8fr 1fr; border-bottom:1px solid var(--border); padding-bottom:8px;' }, [
        el('input', { class: 'input g-name', type: 'text', value: g.Name }),
        el('input', { class: 'input g-fee', type: 'number', min: '0', value: String(g.ShippingFee) }),
        el('input', { class: 'input g-days', type: 'text', value: g.EstimatedDays })
      ]));
    });

    var arx = s.aramex || {};
    document.getElementById('arx-live').value = String(Boolean(arx.liveMode));
    document.getElementById('arx-entity').value = arx.accountEntity || 'CAI';
    document.getElementById('arx-user').value = arx.userName || '';
    document.getElementById('arx-acc').value = arx.accountNumber || '';
    document.getElementById('arx-city').value = arx.originCity || 'Cairo';
    document.getElementById('arx-phone').value = arx.originPhone || '';
    document.getElementById('arx-addr').value = arx.originAddress || '';
  }

  function renderAuditTable() {
    var tbody = document.getElementById('audit-tbody');
    clear(tbody);
    (state.overview.auditLogs || []).forEach(function (a) {
      tbody.appendChild(el('tr', {}, [
        el('td', { style: 'white-space:nowrap; font-size:0.8rem;', text: a.Timestamp }),
        el('td', {}, [el('span', { class: 'status-badge st-confirmed', text: a.Action })]),
        el('td', { text: a.Ip }),
        el('td', { text: a.Details })
      ]));
    });
  }

  function openProductEditor(p) {
    document.getElementById('pe-title').textContent = p ? ('تعديل الموديل: ' + p.Name) : 'إضافة موديل جديد';
    document.getElementById('pe-id').value = p ? p.Id : '';
    document.getElementById('pe-name').value = p ? p.Name : '';
    document.getElementById('pe-cat').value = p ? p.Category : 'رجالي';
    document.getElementById('pe-stock').value = p ? String(p.Stock) : '20';
    document.getElementById('pe-price').value = p ? String(p.Price) : '';
    document.getElementById('pe-sale').value = p ? String(p.SalePrice || 0) : '0';
    document.getElementById('pe-sizes').value = p ? (p.Sizes || []).join(', ') : 'M, L, XL, XXL';
    document.getElementById('pe-colors').value = p ? (p.Colors || []).join(', ') : 'أسود, بيج';
    document.getElementById('pe-desc').value = p ? (p.Description || '') : '';
    document.getElementById('pe-img-url').value = p ? (p.ImageUrl || '/assets/model-hoodie.svg') : '/assets/model-hoodie.svg';
    document.getElementById('pe-featured').value = p ? String(Boolean(p.Featured)) : 'true';
    document.getElementById('pe-active').value = p ? String(Boolean(p.Active)) : 'true';
    document.getElementById('pe-upload-status').textContent = '';
    document.getElementById('prod-modal-backdrop').classList.add('open');
  }

  // Event listeners
  document.getElementById('login-form').addEventListener('submit', function (e) {
    e.preventDefault();
    var err = document.getElementById('lg-error');
    err.style.display = 'none';
    apiFetch('/api/auth/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        username: document.getElementById('lg-user').value.trim(),
        password: document.getElementById('lg-pass').value
      })
    }).then(function (r) {
      if (!r.ok) {
        err.textContent = r.data.error || 'فشل تسجيل الدخول';
        err.style.display = 'block';
        return;
      }
      state.csrfToken = r.data.csrfToken || '';
      showDashboard(r.data.mustChangePassword);
    });
  });

  document.getElementById('btn-logout').addEventListener('click', function () {
    apiFetch('/api/auth/logout', { method: 'POST' }).then(function () {
      state.csrfToken = '';
      showLogin();
    });
  });

  document.querySelectorAll('.tabs-bar .pill').forEach(function (btn) {
    btn.addEventListener('click', function () {
      document.querySelectorAll('.tabs-bar .pill').forEach(function (b) { b.classList.remove('active'); });
      btn.classList.add('active');
      var target = btn.getAttribute('data-tab');
      document.querySelectorAll('.tab-pane').forEach(function (pane) {
        pane.style.display = pane.id === target ? 'block' : 'none';
      });
    });
  });

  document.getElementById('btn-open-new-product').addEventListener('click', function () { openProductEditor(null); });
  document.getElementById('btn-close-pe').addEventListener('click', function () {
    document.getElementById('prod-modal-backdrop').classList.remove('open');
  });

  document.getElementById('pe-file').addEventListener('change', function (e) {
    var file = e.target.files && e.target.files[0];
    if (!file) return;
    var st = document.getElementById('pe-upload-status');
    st.textContent = 'جاري رفع الصورة بأمان...';
    var reader = new FileReader();
    reader.onload = function () {
      apiFetch('/api/admin/upload', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ fileName: file.name, dataBase64: reader.result })
      }).then(function (r) {
        if (!r.ok) {
          st.style.color = 'var(--danger)';
          st.textContent = r.data.error || 'فشل الرفع';
          return;
        }
        document.getElementById('pe-img-url').value = r.data.url;
        st.style.color = 'var(--success)';
        st.textContent = 'تم رفع الصورة بنجاح!';
      });
    };
    reader.readAsDataURL(file);
  });

  document.getElementById('prod-form').addEventListener('submit', function (e) {
    e.preventDefault();
    var id = document.getElementById('pe-id').value;
    var payload = {
      name: document.getElementById('pe-name').value.trim(),
      category: document.getElementById('pe-cat').value,
      stock: parseInt(document.getElementById('pe-stock').value, 10) || 0,
      price: parseFloat(document.getElementById('pe-price').value),
      salePrice: parseFloat(document.getElementById('pe-sale').value) || 0,
      sizes: document.getElementById('pe-sizes').value.split(',').map(function (s) { return s.trim(); }).filter(Boolean),
      colors: document.getElementById('pe-colors').value.split(',').map(function (s) { return s.trim(); }).filter(Boolean),
      description: document.getElementById('pe-desc').value.trim(),
      imageUrl: document.getElementById('pe-img-url').value.trim(),
      featured: document.getElementById('pe-featured').value === 'true',
      active: document.getElementById('pe-active').value === 'true'
    };

    var url = id ? ('/api/admin/products/' + encodeURIComponent(id)) : '/api/admin/products';
    var method = id ? 'PUT' : 'POST';
    apiFetch(url, {
      method: method,
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload)
    }).then(function (r) {
      if (!r.ok) { showToast(r.data.error || 'فشل حفظ الموديل'); return; }
      document.getElementById('prod-modal-backdrop').classList.remove('open');
      showToast(id ? 'تم تحديث الموديل بنجاح' : 'تمت إضافة الموديل بنجاح');
      loadOverview();
    });
  });

  document.getElementById('settings-form').addEventListener('submit', function (e) {
    e.preventDefault();
    var wallets = [];
    document.querySelectorAll('#wallets-editor .wallet-row').forEach(function (row, idx) {
      wallets.push({
        id: 'w-' + (idx + 1),
        provider: row.querySelector('.w-provider').value.trim(),
        number: row.querySelector('.w-number').value.trim(),
        holderName: row.querySelector('.w-holder').value.trim(),
        enabled: row.querySelector('.w-enabled').value === 'true',
        instructions: row.querySelector('.w-inst').value.trim()
      });
    });

    var govs = [];
    document.querySelectorAll('#govs-editor .gov-row').forEach(function (row) {
      govs.push({
        name: row.querySelector('.g-name').value.trim(),
        shippingFee: parseFloat(row.querySelector('.g-fee').value) || 0,
        estimatedDays: row.querySelector('.g-days').value.trim()
      });
    });

    var payload = {
      storeName: document.getElementById('st-name').value.trim(),
      supportPhone: document.getElementById('st-phone').value.trim(),
      storeTagline: document.getElementById('st-tagline').value.trim(),
      codEnabled: document.getElementById('st-cod-enabled').value === 'true',
      codExtraFee: parseFloat(document.getElementById('st-cod-fee').value) || 0,
      wallets: wallets,
      governorates: govs,
      aramex: {
        enabled: true,
        liveMode: document.getElementById('arx-live').value === 'true',
        accountEntity: document.getElementById('arx-entity').value.trim(),
        userName: document.getElementById('arx-user').value.trim(),
        password: document.getElementById('arx-pass').value,
        accountNumber: document.getElementById('arx-acc').value.trim(),
        accountPin: document.getElementById('arx-pin').value,
        originCity: document.getElementById('arx-city').value.trim(),
        originPhone: document.getElementById('arx-phone').value.trim(),
        originAddress: document.getElementById('arx-addr').value.trim()
      }
    };

    apiFetch('/api/admin/settings', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload)
    }).then(function (r) {
      if (!r.ok) { showToast(r.data.error || 'فشل الحفظ'); return; }
      showToast('تم حفظ إعدادات المحفظة والشحن وأرامكس');
      loadOverview();
    });
  });

  document.getElementById('password-form').addEventListener('submit', function (e) {
    e.preventDefault();
    apiFetch('/api/admin/password', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        currentPassword: document.getElementById('pw-current').value,
        newUsername: document.getElementById('pw-new-user').value.trim(),
        newPassword: document.getElementById('pw-new').value
      })
    }).then(function (r) {
      if (!r.ok) { showToast(r.data.error || 'فشل تغيير كلمة المرور'); return; }
      state.csrfToken = r.data.csrfToken || state.csrfToken;
      document.getElementById('pw-current').value = '';
      document.getElementById('pw-new').value = '';
      showToast('تم تحديث كلمة المرور وتأمين الجلسة بنجاح');
      loadOverview();
    });
  });

  checkSession();
})();
