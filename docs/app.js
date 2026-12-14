(function () {
  'use strict';

  var state = {
    settings: null,
    products: [],
    category: 'الكل',
    search: '',
    sort: 'featured',
    cart: loadCart()
  };

  function el(tag, attrs, children) {
    var node = document.createElement(tag);
    if (attrs) {
      Object.keys(attrs).forEach(function (k) {
        if (k === 'class') node.className = attrs[k];
        else if (k === 'text') node.textContent = attrs[k];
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
    setTimeout(function () { t.classList.remove('show'); }, 2600);
  }

  function money(n) {
    return Number(n || 0).toLocaleString('ar-EG') + ' ج.م';
  }

  function effectivePrice(p) {
    return (p.SalePrice > 0 && p.SalePrice < p.Price) ? p.SalePrice : p.Price;
  }

  function normalizeImg(url) {
    if (!url) return './assets/model-hoodie.svg';
    if (url.indexOf('/assets/') === 0) return '.' + url;
    return url;
  }

  function cleanWhatsappNumber(raw) {
    var digits = String(raw || '').replace(/[^0-9]/g, '');
    if (!digits) return '201000000000';
    if (digits.indexOf('01') === 0 && digits.length === 11) {
      return '2' + digits;
    }
    return digits;
  }

  function loadCart() {
    try {
      var raw = localStorage.getItem('bebo_static_cart_v1');
      return raw ? JSON.parse(raw) : [];
    } catch (e) {
      return [];
    }
  }

  function saveCart() {
    try { localStorage.setItem('bebo_static_cart_v1', JSON.stringify(state.cart)); } catch (e) {}
    updateCartBadge();
  }

  function updateCartBadge() {
    var totalQty = state.cart.reduce(function (acc, item) { return acc + item.quantity; }, 0);
    document.getElementById('cart-count').textContent = String(totalQty);
  }

  function applyStoreData(data) {
    state.settings = data.settings || {};
    state.products = (data.products || []).filter(function (p) { return p.Active !== false; });
    applySettingsToPage();
    renderCategories();
    renderProducts();
    populateCheckoutOptions();
  }

  function fetchStore() {
    fetch('./data/store.json', { cache: 'no-store' })
      .then(function (r) {
        if (!r.ok) throw new Error('HTTP ' + r.status);
        return r.json();
      })
      .then(applyStoreData)
      .catch(function () {
        if (window.BEBO_STORE_FALLBACK) {
          applyStoreData(window.BEBO_STORE_FALLBACK);
        } else {
          showToast('تعذر تحميل بيانات المتجر.');
        }
      });
  }

  function applySettingsToPage() {
    if (!state.settings) return;
    document.getElementById('hdr-store-name').textContent = state.settings.storeName || 'بيبو كلوزيس';
    document.getElementById('ftr-store-name').textContent = state.settings.storeName || 'بيبو كلوزيس';
    document.getElementById('hdr-store-tagline').textContent = state.settings.storeTagline || '';
    document.getElementById('ftr-support').textContent =
      'للدعم والاستفسارات واتساب: ' + (state.settings.supportPhone || '');
  }

  function renderCategories() {
    var container = document.getElementById('category-pills');
    clear(container);
    var cats = ['الكل'];
    state.products.forEach(function (p) {
      if (p.Category && cats.indexOf(p.Category) === -1) cats.push(p.Category);
    });
    cats.forEach(function (cat) {
      var btn = el('button', {
        class: 'pill' + (state.category === cat ? ' active' : ''),
        text: cat,
        onClick: function () {
          state.category = cat;
          renderCategories();
          renderProducts();
        }
      });
      container.appendChild(btn);
    });
  }

  function renderProducts() {
    var grid = document.getElementById('products-grid');
    clear(grid);

    var list = state.products.filter(function (p) {
      if (state.category !== 'الكل' && p.Category !== state.category) return false;
      if (state.search) {
        var q = state.search.toLowerCase();
        var hay = ((p.Name || '') + ' ' + (p.Description || '') + ' ' + (p.Category || '')).toLowerCase();
        if (hay.indexOf(q) === -1) return false;
      }
      return true;
    });

    if (state.sort === 'price-asc') {
      list.sort(function (a, b) { return effectivePrice(a) - effectivePrice(b); });
    } else if (state.sort === 'price-desc') {
      list.sort(function (a, b) { return effectivePrice(b) - effectivePrice(a); });
    } else {
      list.sort(function (a, b) { return (b.Featured ? 1 : 0) - (a.Featured ? 1 : 0); });
    }

    if (list.length === 0) {
      grid.appendChild(el('div', { class: 'panel-card', style: 'grid-column:1/-1; text-align:center;' }, [
        el('p', { text: 'مفيش موديلات بالمواصفات دي دلوقتي.' })
      ]));
      return;
    }

    list.forEach(function (p) {
      var hasSale = p.SalePrice > 0 && p.SalePrice < p.Price;
      var discountPct = hasSale ? Math.round(((p.Price - p.SalePrice) / p.Price) * 100) : 0;

      var badges = el('div', { class: 'badge-row' });
      if (p.Stock <= 0) {
        badges.appendChild(el('span', { class: 'tag-pill tag-out', text: 'نفذت الكمية' }));
      } else if (hasSale) {
        badges.appendChild(el('span', { class: 'tag-pill tag-sale', text: 'خصم ' + discountPct + '%' }));
      } else {
        badges.appendChild(el('span', {}));
      }
      if (p.Featured) {
        badges.appendChild(el('span', { class: 'tag-pill tag-featured', text: 'الأكثر طلباً' }));
      }

      var media = el('div', { class: 'product-media', onClick: function () { openProductModal(p); } }, [
        el('img', { src: normalizeImg(p.ImageUrl), alt: p.Name }),
        badges
      ]);

      var sizeChips = el('div', { class: 'product-sizes' });
      (p.Sizes || []).slice(0, 5).forEach(function (s) {
        sizeChips.appendChild(el('span', { class: 'size-chip', text: s }));
      });

      var priceRow = el('div', { class: 'price-row' }, [
        el('span', { class: 'price-current', text: money(effectivePrice(p)) }),
        hasSale ? el('span', { class: 'price-old', text: money(p.Price) }) : null
      ]);

      var addBtn = el('button', {
        class: 'btn btn-primary btn-sm',
        text: p.Stock > 0 ? 'حط في الشنطة' : 'خلصان',
        onClick: function () {
          if (p.Stock <= 0) return;
          openProductModal(p);
        }
      });
      if (p.Stock <= 0) addBtn.disabled = true;

      var detailsBtn = el('button', {
        class: 'btn btn-outline btn-sm',
        text: 'التفاصيل',
        onClick: function () { openProductModal(p); }
      });

      var body = el('div', { class: 'product-body' }, [
        el('div', { class: 'product-cat', text: p.Category }),
        el('div', { class: 'product-name', text: p.Name }),
        sizeChips,
        priceRow,
        el('div', { class: 'product-actions' }, [addBtn, detailsBtn])
      ]);

      grid.appendChild(el('article', { class: 'product-card' }, [media, body]));
    });
  }

  function openProductModal(p) {
    document.getElementById('pm-title').textContent = p.Name;
    var body = document.getElementById('pm-body');
    clear(body);

    var sizeSel = el('select', { class: 'select', id: 'pm-size' });
    (p.Sizes || ['M', 'L', 'XL']).forEach(function (s) {
      sizeSel.appendChild(el('option', { value: s, text: s }));
    });

    var colorSel = el('select', { class: 'select', id: 'pm-color' });
    (p.Colors || ['قياسي']).forEach(function (c) {
      colorSel.appendChild(el('option', { value: c, text: c }));
    });

    var qtyInput = el('input', { class: 'input', type: 'number', min: '1', max: String(Math.max(1, p.Stock)), value: '1' });

    var addAction = el('button', {
      class: 'btn btn-gold',
      style: 'width:100%; margin-top:8px;',
      text: p.Stock > 0 ? 'حط في الشنطة' : 'خلصان حالياً',
      onClick: function () {
        if (p.Stock <= 0) return;
        var qty = Math.max(1, Math.min(p.Stock, parseInt(qtyInput.value, 10) || 1));
        addToCart(p, sizeSel.value, colorSel.value, qty);
        closeModal('product-modal-backdrop');
        openCart();
      }
    });
    if (p.Stock <= 0) addAction.disabled = true;

    var hasSale = p.SalePrice > 0 && p.SalePrice < p.Price;
    var grid = el('div', { class: 'form-grid' }, [
      el('div', {}, [
        el('img', {
          src: normalizeImg(p.ImageUrl),
          alt: p.Name,
          style: 'width:100%; border-radius:12px; border:1px solid var(--border);'
        })
      ]),
      el('div', { style: 'display:flex; flex-direction:column; gap:12px;' }, [
        el('div', { class: 'product-cat', text: p.Category + ' · كود: ' + p.Id }),
        el('div', { class: 'price-row' }, [
          el('span', { class: 'price-current', text: money(effectivePrice(p)) }),
          hasSale ? el('span', { class: 'price-old', text: money(p.Price) }) : null
        ]),
        el('p', { style: 'color:var(--ink-muted); font-size:0.93rem;', text: p.Description || '' }),
        el('div', { style: 'font-size:0.85rem; font-weight:700; color:var(--success);', text: 'المخزون المتاح: ' + p.Stock + ' قطعة' }),
        el('div', { class: 'form-group' }, [el('label', { class: 'form-label', text: 'المقاس' }), sizeSel]),
        el('div', { class: 'form-group' }, [el('label', { class: 'form-label', text: 'اللون' }), colorSel]),
        el('div', { class: 'form-group' }, [el('label', { class: 'form-label', text: 'الكمية' }), qtyInput]),
        addAction
      ])
    ]);

    body.appendChild(grid);
    openModal('product-modal-backdrop');
  }

  function addToCart(p, size, color, quantity) {
    var existing = null;
    state.cart.forEach(function (item) {
      if (item.productId === p.Id && item.size === size && item.color === color) existing = item;
    });
    if (existing) {
      existing.quantity = Math.min(p.Stock, existing.quantity + quantity);
    } else {
      state.cart.push({
        productId: p.Id,
        name: p.Name,
        imageUrl: normalizeImg(p.ImageUrl),
        unitPrice: effectivePrice(p),
        size: size,
        color: color,
        quantity: quantity
      });
    }
    saveCart();
    renderCart();
    showToast('اتضاف للشنطة');
  }

  function renderCart() {
    var container = document.getElementById('cart-items');
    clear(container);
    var subtotal = 0;

    if (state.cart.length === 0) {
      container.appendChild(el('p', { style: 'text-align:center; color:var(--ink-muted); margin-top:32px;', text: 'الشنطة فاضية لسه.' }));
      document.getElementById('cart-subtotal').textContent = money(0);
      return;
    }

    state.cart.forEach(function (item, idx) {
      var prod = state.products.filter(function (p) { return p.Id === item.productId; })[0];
      var livePrice = prod ? effectivePrice(prod) : item.unitPrice;
      item.unitPrice = livePrice;
      subtotal += livePrice * item.quantity;

      var row = el('div', { class: 'cart-item' }, [
        el('img', { src: normalizeImg(item.imageUrl), alt: item.name }),
        el('div', {}, [
          el('div', { style: 'font-weight:800; font-size:0.95rem;', text: item.name }),
          el('div', { style: 'font-size:0.8rem; color:var(--ink-muted);', text: 'المقاس: ' + item.size + ' · اللون: ' + item.color }),
          el('div', { style: 'font-weight:800; margin-top:4px;', text: money(livePrice * item.quantity) }),
          el('div', { class: 'qty-bar' }, [
            el('button', {
              class: 'qty-btn', text: '-',
              onClick: function () {
                if (item.quantity > 1) item.quantity--;
                else state.cart.splice(idx, 1);
                saveCart();
                renderCart();
              }
            }),
            el('span', { text: String(item.quantity) }),
            el('button', {
              class: 'qty-btn', text: '+',
              onClick: function () {
                item.quantity++;
                saveCart();
                renderCart();
              }
            }),
            el('button', {
              class: 'btn btn-danger btn-sm',
              style: 'margin-right:auto; padding:2px 8px;',
              text: 'حذف',
              onClick: function () {
                state.cart.splice(idx, 1);
                saveCart();
                renderCart();
              }
            })
          ])
        ])
      ]);
      container.appendChild(row);
    });

    document.getElementById('cart-subtotal').textContent = money(subtotal);
  }

  function populateCheckoutOptions() {
    if (!state.settings) return;
    var govSel = document.getElementById('co-gov');
    clear(govSel);
    (state.settings.governorates || []).forEach(function (g) {
      govSel.appendChild(el('option', {
        value: g.Name,
        text: g.Name + ' (' + money(g.ShippingFee) + ' · ' + g.EstimatedDays + ')'
      }));
    });

    var enabledWallets = (state.settings.wallets || []).filter(function (w) { return w.Enabled !== false; });
    var paySel = document.getElementById('co-payment-method');
    clear(paySel);
    if (enabledWallets.length > 0) {
      paySel.appendChild(el('option', { value: 'wallet', text: 'المحفظة الإلكترونية (تحويل مباشر)' }));
    }
    if (state.settings.codEnabled) {
      paySel.appendChild(el('option', { value: 'cod', text: 'الدفع عند الاستلام (COD)' }));
    }

    var wSel = document.getElementById('co-wallet-provider');
    clear(wSel);
    enabledWallets.forEach(function (w) {
      wSel.appendChild(el('option', { value: w.Provider, text: w.Provider }));
    });

    updateWalletInfoUI();
    updateCheckoutTotals();
  }

  function updateWalletInfoUI() {
    if (!state.settings) return;
    var payMethod = document.getElementById('co-payment-method').value;
    var walletSection = document.getElementById('co-wallet-section');
    walletSection.style.display = payMethod === 'wallet' ? 'block' : 'none';

    var selectedProvider = document.getElementById('co-wallet-provider').value;
    var found = (state.settings.wallets || []).filter(function (w) { return w.Provider === selectedProvider; })[0];
    if (found) {
      document.getElementById('co-wallet-number-display').textContent = found.Number + (found.HolderName ? ' (' + found.HolderName + ')' : '');
      document.getElementById('co-wallet-instructions').textContent = found.Instructions || '';
    }
  }

  function updateCheckoutTotals() {
    if (!state.settings) return;
    var subtotal = state.cart.reduce(function (acc, i) { return acc + i.unitPrice * i.quantity; }, 0);
    var govName = document.getElementById('co-gov').value;
    var gov = (state.settings.governorates || []).filter(function (g) { return g.Name === govName; })[0];
    var shipFee = gov ? gov.ShippingFee : 0;
    var days = gov ? gov.EstimatedDays : '-';
    var payMethod = document.getElementById('co-payment-method').value;
    var codFee = (payMethod === 'cod') ? (state.settings.codExtraFee || 0) : 0;

    document.getElementById('co-sum-sub').textContent = money(subtotal);
    document.getElementById('co-sum-ship').textContent = money(shipFee);
    document.getElementById('co-sum-days').textContent = days;
    document.getElementById('co-sum-cod-row').style.display = codFee > 0 ? 'flex' : 'none';
    document.getElementById('co-sum-cod').textContent = money(codFee);
    document.getElementById('co-sum-total').textContent = money(subtotal + shipFee + codFee);
  }

  function submitOrder(e) {
    e.preventDefault();
    var errBox = document.getElementById('co-error');
    errBox.style.display = 'none';

    var name = document.getElementById('co-name').value.trim();
    var phone = document.getElementById('co-phone').value.trim();
    var govName = document.getElementById('co-gov').value;
    var city = document.getElementById('co-city').value.trim();
    var address = document.getElementById('co-address').value.trim();
    var notes = document.getElementById('co-notes').value.trim();
    var payMethod = document.getElementById('co-payment-method').value;
    var walletProvider = document.getElementById('co-wallet-provider').value;
    var walletSender = document.getElementById('co-wallet-sender').value.trim();
    var walletTxRef = document.getElementById('co-wallet-txref').value.trim();

    if (name.length < 2) { errBox.textContent = 'يرجى كتابة الاسم بالكامل.'; errBox.style.display = 'block'; return; }
    if (!/^[0-9+\-\s]{8,18}$/.test(phone)) { errBox.textContent = 'يرجى إدخال رقم موبايل صحيح.'; errBox.style.display = 'block'; return; }
    if (address.length < 5) { errBox.textContent = 'يرجى كتابة العنوان بالتفصيل.'; errBox.style.display = 'block'; return; }
    if (payMethod === 'wallet' && (!/^[0-9+\-\s]{8,18}$/.test(walletSender) || walletTxRef.length < 3)) {
      errBox.textContent = 'يرجى إدخال رقم المحفظة المُحوّل منها ورقم العملية المرجعي.';
      errBox.style.display = 'block';
      return;
    }

    var gov = (state.settings.governorates || []).filter(function (g) { return g.Name === govName; })[0];
    var shipFee = gov ? gov.ShippingFee : 0;
    var days = gov ? gov.EstimatedDays : '2 - 4 أيام';
    var codFee = (payMethod === 'cod') ? (state.settings.codExtraFee || 0) : 0;
    var subtotal = 0;

    var itemsLines = state.cart.map(function (item, idx) {
      var prod = state.products.filter(function (p) { return p.Id === item.productId; })[0];
      var price = prod ? effectivePrice(prod) : item.unitPrice;
      var lineTotal = price * item.quantity;
      subtotal += lineTotal;
      return (idx + 1) + '. ' + item.name + ' (' + item.productId + ') | المقاس: ' + item.size + ' | اللون: ' + item.color + ' | الكمية: ' + item.quantity + ' | السعر: ' + lineTotal + ' ج.م';
    });

    var total = subtotal + shipFee + codFee;
    var orderCode = 'BEBO-' + String(Math.floor(1000 + Math.random() * 9000));

    var paymentText = payMethod === 'wallet'
      ? ('المحفظة الإلكترونية: ' + walletProvider + '\nرقم المحفظة المحول منها: ' + walletSender + '\nرقم العملية المرجعي: ' + walletTxRef)
      : ('الدفع عند الاستلام (رسوم إضافية: ' + codFee + ' ج.م)');

    var waMessage =
      '🛍️ *طلب جديد من متجر ' + (state.settings.storeName || 'بيبو كلوزيس') + '*\n' +
      '🔖 *رقم الطلب:* ' + orderCode + '\n\n' +
      '👤 *الاسم:* ' + name + '\n' +
      '📱 *الموبايل:* ' + phone + '\n' +
      '📍 *المحافظة:* ' + govName + ' - ' + city + '\n' +
      '🏠 *العنوان:* ' + address + '\n' +
      (notes ? ('📝 *ملاحظات:* ' + notes + '\n') : '') +
      '\n📦 *الموديلات المطلوبة:*\n' + itemsLines.join('\n') + '\n\n' +
      '💵 *حساب القطع:* ' + subtotal + ' ج.م\n' +
      '🚚 *شحن أرامكس:* ' + shipFee + ' ج.م (' + days + ')\n' +
      (codFee > 0 ? ('💳 *رسوم الدفع عند الاستلام:* ' + codFee + ' ج.م\n') : '') +
      '✅ *الإجمالي المطلوب:* ' + total + ' ج.م\n\n' +
      '💰 *طريقة الدفع:*\n' + paymentText;

    var waPhone = cleanWhatsappNumber(state.settings.supportWhatsapp || state.settings.supportPhone);
    var waUrl = 'https://wa.me/' + waPhone + '?text=' + encodeURIComponent(waMessage);

    state.cart = [];
    saveCart();
    renderCart();

    window.open(waUrl, '_blank', 'noopener,noreferrer');

    document.getElementById('checkout-form').style.display = 'none';
    var box = document.getElementById('co-success-box');
    clear(box);
    box.style.display = 'block';
    box.appendChild(el('div', { class: 'alert alert-success', text: 'تم تجهيز الأوردر وإرساله إلى واتساب المتجر!' }));
    box.appendChild(el('p', { style: 'font-size:1.05rem; margin:8px 0;', text: 'رقم الطلب المرجعي:' }));
    box.appendChild(el('div', {
      style: 'font-size:1.65rem; font-weight:900; color:var(--gold-dark); margin-bottom:10px;',
      text: orderCode
    }));
    box.appendChild(el('p', {
      style: 'color:var(--ink-muted); margin-bottom:16px;',
      text: 'الإجمالي: ' + money(total) + ' · التوصيل المتوقع عبر أرامكس: ' + days
    }));
    box.appendChild(el('div', { style: 'display:flex; gap:10px; justify-content:center; flex-wrap:wrap;' }, [
      el('a', {
        class: 'btn btn-gold',
        href: waUrl,
        target: '_blank',
        rel: 'noopener noreferrer',
        text: 'إرسال الأوردر على واتساب الآن'
      }),
      el('button', {
        class: 'btn btn-outline',
        text: 'نسخ تفاصيل الأوردر',
        onClick: function () {
          if (navigator.clipboard) {
            navigator.clipboard.writeText(waMessage);
            showToast('تم نسخ تفاصيل الأوردر');
          }
        }
      })
    ]));
  }

  function openModal(id) { document.getElementById(id).classList.add('open'); }
  function closeModal(id) { document.getElementById(id).classList.remove('open'); }
  function openCart() { renderCart(); document.getElementById('cart-drawer-backdrop').classList.add('open'); }
  function closeCart() { document.getElementById('cart-drawer-backdrop').classList.remove('open'); }

  document.getElementById('search-input').addEventListener('input', function (e) {
    state.search = e.target.value.trim();
    renderProducts();
  });
  document.getElementById('sort-select').addEventListener('change', function (e) {
    state.sort = e.target.value;
    renderProducts();
  });

  document.getElementById('btn-open-cart').addEventListener('click', openCart);
  document.getElementById('btn-close-cart').addEventListener('click', closeCart);
  document.getElementById('btn-close-pm').addEventListener('click', function () { closeModal('product-modal-backdrop'); });
  document.getElementById('btn-close-checkout').addEventListener('click', function () { closeModal('checkout-backdrop'); });
  document.getElementById('btn-open-track').addEventListener('click', function () { openModal('track-backdrop'); });
  document.getElementById('btn-hero-track').addEventListener('click', function () { openModal('track-backdrop'); });
  document.getElementById('btn-close-track').addEventListener('click', function () { closeModal('track-backdrop'); });

  document.getElementById('btn-go-checkout').addEventListener('click', function () {
    if (state.cart.length === 0) {
      showToast('حط موديلات في الشنطة الأول');
      return;
    }
    closeCart();
    document.getElementById('checkout-form').style.display = 'block';
    document.getElementById('co-success-box').style.display = 'none';
    document.getElementById('co-error').style.display = 'none';
    updateWalletInfoUI();
    updateCheckoutTotals();
    openModal('checkout-backdrop');
  });

  document.getElementById('co-gov').addEventListener('change', updateCheckoutTotals);
  document.getElementById('co-payment-method').addEventListener('change', function () {
    updateWalletInfoUI();
    updateCheckoutTotals();
  });
  document.getElementById('co-wallet-provider').addEventListener('change', updateWalletInfoUI);
  document.getElementById('btn-copy-wallet').addEventListener('click', function () {
    var selectedProvider = document.getElementById('co-wallet-provider').value;
    var found = (state.settings.wallets || []).filter(function (w) { return w.Provider === selectedProvider; })[0];
    if (found && navigator.clipboard) {
      navigator.clipboard.writeText(found.Number);
      showToast('تم نسخ رقم المحفظة: ' + found.Number);
    }
  });

  document.getElementById('checkout-form').addEventListener('submit', submitOrder);

  document.getElementById('track-form').addEventListener('submit', function (e) {
    e.preventDefault();
    var code = document.getElementById('tr-code').value.trim();
    var phone = document.getElementById('tr-phone').value.trim();
    var waPhone = cleanWhatsappNumber(state.settings && (state.settings.supportWhatsapp || state.settings.supportPhone));
    var msg = 'السلام عليكم، كنت حابب أتابع حالة طلبي في بيبو كلوزيس.\n' +
      (code ? ('رقم الطلب: ' + code + '\n') : '') +
      'رقم الموبايل: ' + phone;
    window.open('https://wa.me/' + waPhone + '?text=' + encodeURIComponent(msg), '_blank', 'noopener,noreferrer');
  });

  updateCartBadge();
  fetchStore();
})();
