// The prices as Paddle has them now. Until they arrive, or when they cannot be read, the page shows the ones written in services.json.
(function () {
  var api = "{{api}}"; if (!api) return;
  fetch(api + "/prices", { method: "POST", headers: { "Content-Type": "application/json" }, body: "{}" }).then(function (r) { return r.ok ? r.json() : null; }).then(function (d) {
    if (!d || !d.prices) return;
    document.querySelectorAll("[data-price]").forEach(function (e) {
      var p = d.prices[e.dataset.price]; if (!p) return;
      var f = new Intl.NumberFormat("en-US", { style: "currency", currency: p.currency });
      e.textContent = f.format(p.amount / Math.pow(10, f.resolvedOptions().maximumFractionDigits));
    });
  }).catch(function () { });
})();
