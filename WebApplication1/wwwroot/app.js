const state = { authenticated:false, role:null, profile:null, currentView:"portfolio", editProjectId:null, projects:[], clients:[], portfolio:[], invoices:[] };
const statuses = ["Lead","Proposal","Active","Review"];
const statusNames = { Lead:"リード",Proposal:"提案",Active:"進行中",Review:"レビュー",Complete:"完了" };

function nextStatus(status) {
  const next = { Lead:"Proposal", Proposal:"Active", Active:"Review", Review:"Complete" };
  return next[status] || "Complete";
}

async function api(path, options={}) {
  const response = await fetch(path, { ...options, headers:{ "Content-Type":"application/json", ...(options.headers||{}) }});
  if (!response.ok) {
    const body = await response.text();
    let message = response.statusText || "リクエストに失敗しました";
    try {
      const problem = JSON.parse(body);
      message = problem.detail || problem.message || problem.title || message;
    } catch {}
    throw new Error(message);
  }
  if (response.status === 204) return null;
  const body = await response.text();
  return body ? JSON.parse(body) : null;
}

async function loadSession() {
  const response = await fetch("/api/auth/me");
  state.authenticated = response.ok;
  const account = response.ok ? await response.json() : null;
  state.role = account?.role || null;
  state.profile = account;
  document.querySelector("#authButton").hidden = false;
  document.querySelector("#authButton").textContent = state.authenticated ? "ログアウト" : "管理者ログイン";
  document.querySelector("#addButton").hidden = !state.authenticated;
  document.querySelectorAll("[data-authenticated-only]").forEach(item => {
    item.hidden = !state.authenticated;
  });
  document.querySelectorAll("[data-admin-only]").forEach(item => {
    item.hidden = state.role !== "Admin";
  });

  if (state.authenticated) {
    await loadAdmin();
    showView("board");
  } else {
    showView("portfolio");
    const loginPaths = ["/login", "/login/", "/admin", "/admin/"];
    if (loginPaths.includes(location.pathname.toLowerCase())) {
      document.querySelector("#loginDialog").showModal();
    }
    if (location.pathname.toLowerCase() === "/register") {
      document.querySelector("#registerDialog").showModal();
    }
  }
}

function loadMyPage() {
  if (!state.profile) return;
  document.querySelector('#profileForm input[name="username"]').value = state.profile.username || "";
  document.querySelector('#profileForm input[name="email"]').value = state.profile.email || "";
  document.querySelector('#profileForm input[name="password"]').value = "";
  document.querySelector("#profileIcon").value = "";
  document.querySelector("#profileIconPreview").src = state.profile.iconUrl || "/icon-192.png";
  document.querySelector("#profileError").textContent = "";
}

async function loadAdmin() {
  const [projects, clients, invoices] = await Promise.all([
    api("/api/projects"), api("/api/clients"), api("/api/invoices")
  ]);
  state.projects = projects; state.clients = clients; state.invoices = invoices;
  renderBoard(); renderClients(); renderInvoices();
  renderCompletedProjects();
}

function renderCompletedProjects() {
  const completed = state.projects.filter(project => project.status === "Complete");
  document.querySelector("#completedProjectRows").innerHTML = completed.map(project => `
    <tr>
      <td>${escapeHtml(project.title)}</td>
      <td>${escapeHtml(project.client?.name || "未割当")}</td>
      <td>${escapeHtml(project.description || "詳細未設定")}</td>
      <td>¥${project.budget.toLocaleString()}</td>
      <td>${project.dueDate ? new Date(project.dueDate).toLocaleDateString("ja-JP") : "未設定"}</td>
    </tr>`).join("");
  document.querySelector("#noCompletedProjects").classList.toggle("hidden", completed.length > 0);
}

async function loadPortfolio() {
  const grid = document.querySelector("#portfolioGrid");
  try {
    state.portfolio = await api("/api/portfolio");
    grid.innerHTML = state.portfolio.length
      ? state.portfolio.map(item => `
        <article class="portfolio-card">
          ${safeImageUrl(item.imageUrl) ? `<img src="${escapeHtml(safeImageUrl(item.imageUrl))}" alt="${escapeHtml(item.title)}">` : '<div class="portfolio-image-empty">画像なし</div>'}
          <div class="portfolio-copy"><h3>${escapeHtml(item.title)}</h3><p>${escapeHtml(item.summary)}</p>
          ${(item.tags || "").split(",").filter(Boolean).map(tag => `<span class="tag">${escapeHtml(tag.trim())}</span>`).join("")}
          ${safeHttpUrl(item.url) ? `<a class="portfolio-link" href="${escapeHtml(safeHttpUrl(item.url))}" target="_blank" rel="noopener noreferrer">作品を見る ↗</a>` : ""}
          ${state.role === "Admin" ? `<button class="delete-button" data-delete-portfolio="${item.id}" type="button">削除</button>` : ""}</div>
        </article>`).join("")
      : '<p class="portfolio-empty">公開中の作品はまだありません。</p>';
    document.querySelectorAll("[data-delete-portfolio]").forEach(button => button.addEventListener("click", async () => {
      if (!confirm("この作品を削除しますか？")) return;
      button.disabled = true;
      try {
        await api(`/api/portfolio/${button.dataset.deletePortfolio}`, { method:"DELETE", body:"{}" });
        await loadPortfolio();
      } catch (error) {
        button.disabled = false;
        alert(error.message || "作品を削除できませんでした。");
      }
    }));
  } catch (error) {
    grid.innerHTML = `<p class="portfolio-empty" role="alert">作品を読み込めませんでした: ${escapeHtml(error.message)}</p>`;
  }
}

function renderBoard() {
  const total = state.projects.reduce((sum, project) => sum + project.budget, 0);
  const active = state.projects.filter(p => p.status === "Active").length;
  document.querySelector("#metrics").innerHTML = `
    <div class="metric"><small>案件総数</small><strong>${state.projects.length}</strong></div>
    <div class="metric"><small>進行中</small><strong>${active}</strong></div>
    <div class="metric"><small>クライアント</small><strong>${state.clients.length}</strong></div>
    <div class="metric"><small>総プロジェクト額</small><strong>¥${Math.round(total).toLocaleString()}</strong></div>`;

  document.querySelector("#kanban").innerHTML = statuses.map(status => {
    const items = state.projects.filter(p => p.status === status);
    return `<section class="column"><div class="column-header"><span>${statusNames[status]}</span><span class="count">${items.length}</span></div>
      ${items.map(project => `
        <article class="project-card" data-id="${project.id}">
          <h3>${escapeHtml(project.title)}</h3>
          <p>${escapeHtml(project.description || "詳細未設定")}</p>
          <div class="card-foot"><span>${project.client?.name || "未割当"}</span><span class="budget">¥${project.budget.toLocaleString()}</span></div>
          ${state.authenticated ? `<button class="step-button edit-button" data-edit-project="${project.id}" type="button">案件を編集</button>` : ""}
          ${state.authenticated ? `<button class="step-button" data-advance-project="${project.id}" type="button">ステップアップ → ${statusNames[nextStatus(project.status)]}</button>` : ""}
          ${state.role === "Admin" ? `<button class="delete-button project-delete" data-delete-project="${project.id}" type="button">削除</button>` : ""}
        </article>`).join("")}
    </section>`;
  }).join("");
  document.querySelectorAll("[data-advance-project]").forEach(button => button.addEventListener("click", async event => {
    event.stopPropagation();
    button.disabled = true;
    try {
      await api(`/api/projects/${button.dataset.advanceProject}/advance`, { method:"PATCH", body:"{}" });
      await loadAdmin();
    } catch (error) {
      button.disabled = false;
      alert(error.message || "ステップアップに失敗しました。");
    }
  }));
  document.querySelectorAll("[data-edit-project]").forEach(button => button.addEventListener("click", event => {
    event.stopPropagation();
    openProjectEditor(button.dataset.editProject);
  }));
  document.querySelectorAll("[data-delete-project]").forEach(button => button.addEventListener("click", async event => {
    event.stopPropagation();
    if (!confirm("この案件を削除しますか？")) return;
    button.disabled = true;
    try {
      await api(`/api/projects/${button.dataset.deleteProject}`, { method:"DELETE", body:"{}" });
      await loadAdmin();
    } catch (error) {
      button.disabled = false;
      alert(error.message || "案件を削除できませんでした。");
    }
  }));
}

function renderClients() {
  document.querySelector("#clientRows").innerHTML = state.clients.map(client =>
    `<tr><td>${escapeHtml(client.name)}</td><td>${escapeHtml(client.company)}</td><td>${escapeHtml(client.email)}</td><td>${escapeHtml(client.phone)}</td>${state.role === "Admin" ? `<td><button class="delete-button" data-delete-client="${client.id}" type="button">削除</button></td>` : ""}</tr>`
  ).join("");
  document.querySelectorAll("[data-delete-client]").forEach(button => button.addEventListener("click", async () => {
    if (!confirm("このクライアントを削除しますか？")) return;
    button.disabled = true;
    try {
      await api(`/api/clients/${button.dataset.deleteClient}`, { method:"DELETE", body:"{}" });
      await loadAdmin();
    } catch (error) {
      button.disabled = false;
      alert(error.message || "クライアントを削除できませんでした。");
    }
  }));
}

function renderInvoices() {
  document.querySelector("#invoiceRows").innerHTML = state.invoices.map(invoice =>
    `<tr><td>${escapeHtml(invoice.number)}</td><td>${invoice.projectId}</td><td>¥${invoice.amount.toLocaleString()}</td><td>${new Date(invoice.dueDate).toLocaleDateString("ja-JP")}</td><td>${invoice.paid ? "支払済" : "未払い"}</td>${state.role === "Admin" ? `<td><button class="delete-button" data-delete-invoice="${invoice.id}" type="button">削除</button></td>` : ""}</tr>`
  ).join("");
  document.querySelectorAll("[data-delete-invoice]").forEach(button => button.addEventListener("click", async () => {
    if (!confirm("この請求情報を削除しますか？")) return;
    button.disabled = true;
    try {
      await api(`/api/invoices/${button.dataset.deleteInvoice}`, { method:"DELETE", body:"{}" });
      await loadAdmin();
    } catch (error) {
      button.disabled = false;
      alert(error.message || "請求情報を削除できませんでした。");
    }
  }));
}

function openProjectEditor(projectId) {
  const project = state.projects.find(item => item.id === Number(projectId));
  if (!project) return;
  state.editProjectId = project.id;
  const dialog = document.querySelector("#projectDialog");
  dialog.querySelector(".eyebrow").textContent = "EDIT PROJECT";
  dialog.querySelector("h2").textContent = "案件を編集";
  const form = document.querySelector("#projectForm");
  form.elements.title.value = project.title;
  form.elements.description.value = project.description || "";
  form.elements.status.value = project.status;
  form.elements.budget.value = project.budget;
  form.elements.dueDate.value = project.dueDate
    ? new Date(project.dueDate).toISOString().slice(0, 10)
    : "";
  dialog.showModal();
}

async function loadPendingUsers(users) {
  document.querySelector("#pendingUserRows").innerHTML = users.map(user => `
    <tr>
      <td>${escapeHtml(user.username)}</td>
      <td>${escapeHtml(user.email)}</td>
      <td>${new Date(user.createdAt).toLocaleString("ja-JP")}</td>
      <td><button class="approve-button" data-user-id="${user.id}">承認する</button> <button class="delete-button" data-delete-user="${user.id}" type="button">申請を削除</button></td>
    </tr>`).join("");
  document.querySelector("#noPendingUsers").classList.toggle("hidden", users.length > 0);
  document.querySelectorAll(".approve-button").forEach(button => button.addEventListener("click", async () => {
    button.disabled = true;
    try {
      const result = await api(`/api/admin/users/${button.dataset.userId}/approve`, { method:"POST", body:"{}" });
      await loadUserManagement();
      if (!result.emailSent) alert(result.message);
    } catch (error) {
      button.disabled = false;
      alert(error.message || "承認に失敗しました。");
    }
  }));
  document.querySelectorAll("[data-delete-user]").forEach(button => button.addEventListener("click", async () => {
    if (!confirm("このアカウント申請を削除しますか？")) return;
    button.disabled = true;
    try {
      await api(`/api/admin/users/${button.dataset.deleteUser}`, { method:"DELETE", body:"{}" });
      await loadUserManagement();
    } catch (error) {
      button.disabled = false;
      alert(error.message || "申請を削除できませんでした。");
    }
  }));
}

async function loadApprovedUsers(users) {
  document.querySelector("#approvedUserRows").innerHTML = users.map(user => `
    <tr>
      <td>${escapeHtml(user.username)}</td>
      <td>${escapeHtml(user.email)}</td>
      <td><button class="approve-button" data-reset-password="${user.id}" data-username="${escapeHtml(user.username)}" type="button">仮パスワードを設定</button></td>
    </tr>`).join("");
  document.querySelector("#noApprovedUsers").classList.toggle("hidden", users.length > 0);
  document.querySelectorAll("[data-reset-password]").forEach(button => button.addEventListener("click", () => {
    const form = document.querySelector("#adminResetPasswordForm");
    form.dataset.userId = button.dataset.resetPassword;
    document.querySelector("#adminResetPasswordUsername").textContent =
      `対象ユーザー: ${button.dataset.username}`;
    document.querySelector("#adminResetPasswordError").textContent = "";
    document.querySelector("#adminResetPasswordSuccess").classList.add("hidden");
    document.querySelector("#adminResetPasswordSubmit").disabled = false;
    setPasswordVisibility(form.elements.password, false);
    form.elements.password.value = "";
    document.querySelector("#adminResetPasswordDialog").showModal();
  }));
}

async function loadUserManagement() {
  const [pendingUsers, approvedUsers] = await Promise.all([
    api("/api/admin/users/pending"),
    api("/api/admin/users/approved")
  ]);
  await loadPendingUsers(pendingUsers);
  await loadApprovedUsers(approvedUsers);
}

function escapeHtml(value="") {
  return String(value).replace(/[&<>"']/g, character => ({ "&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#039;" }[character]));
}

function safeHttpUrl(value="") {
  try {
    const url = new URL(value);
    return url.protocol === "https:" || url.protocol === "http:" ? url.href : "";
  } catch {
    return "";
  }
}

function safeImageUrl(value="") {
  if (/^\/uploads\/[a-f0-9]{32}\.(?:jpg|png|webp)$/.test(value)) return value;
  return safeHttpUrl(value);
}

function hasWildcardPassword(value) {
  return /[*?\[\]]/.test(value);
}

function isValidUsername(value) {
  return /^[A-Za-z0-9._-]{3,32}$/.test(value);
}

function setPasswordVisibility(input, isVisible) {
  input.type = isVisible ? "text" : "password";
  const toggle = input.closest(".password-input-wrap").querySelector(".password-toggle");
  toggle.setAttribute("aria-label", isVisible ? "パスワードを隠す" : "パスワードを表示");
  toggle.setAttribute("aria-pressed", String(isVisible));
  toggle.querySelector(".password-eye-icon").hidden = isVisible;
  toggle.querySelector(".password-eye-off-icon").hidden = !isVisible;
}

function showView(requestedView) {
  const adminOnlyViews = ["users"];
  const authOnlyViews = ["board","completed","clients","billing","mypage"];
  const view = (!state.authenticated && authOnlyViews.includes(requestedView))
    || (adminOnlyViews.includes(requestedView) && state.role !== "Admin")
    ? "portfolio"
    : requestedView;
  state.currentView = view;
  document.querySelectorAll(".nav-item").forEach(item => item.classList.remove("active"));
  document.querySelector(`.nav-item[data-view="${view}"]`)?.classList.add("active");
  document.querySelectorAll(".view").forEach(section => section.classList.add("hidden"));
  document.querySelector(`#${view}View`).classList.remove("hidden");
  const titles = { board:"案件ボード",portfolio:"ポートフォリオ",completed:"完了案件",clients:"クライアント",billing:"請求・見積",users:"ユーザー承認",mypage:"マイページ" };
  document.querySelector("#pageTitle").textContent = titles[view];
  document.querySelector("#eyebrow").textContent = view === "board" ? "WORKFLOW" : "LUCK ABYSS STUDIO";
  document.querySelector("#addButton").hidden = !state.authenticated || view === "completed";
  document.querySelector("#addButton").textContent = view === "portfolio" ? "+ 作品を追加" : "+ 新規案件";
  if (view === "portfolio") loadPortfolio();
  if (view === "completed") renderCompletedProjects();
  if (view === "mypage") loadMyPage();
  if (view === "users") loadUserManagement().catch(error => {
    document.querySelector("#pendingUserRows").innerHTML =
      `<tr><td colspan="4" role="alert">${escapeHtml(error.message || "ユーザー一覧を読み込めませんでした。")}</td></tr>`;
    document.querySelector("#noPendingUsers").classList.add("hidden");
    document.querySelector("#approvedUserRows").innerHTML =
      `<tr><td colspan="3" role="alert">${escapeHtml(error.message || "ユーザー一覧を読み込めませんでした。")}</td></tr>`;
    document.querySelector("#noApprovedUsers").classList.add("hidden");
  });
}

document.querySelectorAll(".nav-item").forEach(button => button.addEventListener("click", () => {
  showView(button.dataset.view);
}));

document.querySelector("#addButton").addEventListener("click", () => {
  if (state.currentView === "portfolio") {
    document.querySelector("#portfolioDialog").showModal();
    return;
  }
  state.editProjectId = null;
  const dialog = document.querySelector("#projectDialog");
  const form = document.querySelector("#projectForm");
  form.reset();
  dialog.querySelector(".eyebrow").textContent = "NEW PROJECT";
  dialog.querySelector("h2").textContent = "案件を追加";
  dialog.showModal();
});
document.querySelector("#closeProject").addEventListener("click", () => {
  state.editProjectId = null;
  document.querySelector("#projectDialog").close();
});
document.querySelector("#projectDialog").addEventListener("close", () => {
  state.editProjectId = null;
});
document.querySelector("#closePortfolio").addEventListener("click", () => document.querySelector("#portfolioDialog").close());
document.querySelector("#closeLogin").addEventListener("click", () => document.querySelector("#loginDialog").close());
document.querySelector("#closeRegister").addEventListener("click", () => document.querySelector("#registerDialog").close());

let portfolioPreviewUrl;
document.querySelector("#portfolioImage").addEventListener("change", event => {
  const file = event.currentTarget.files[0];
  const preview = document.querySelector("#portfolioImagePreview");
  const error = document.querySelector("#portfolioError");
  error.textContent = "";
  if (portfolioPreviewUrl) URL.revokeObjectURL(portfolioPreviewUrl);
  portfolioPreviewUrl = undefined;

  if (!file) {
    preview.classList.add("hidden");
    return;
  }

  if (file.size > 5 * 1024 * 1024) {
    error.textContent = "画像は5MB以下のファイルを選択してください。";
    event.currentTarget.value = "";
    preview.classList.add("hidden");
    return;
  }

  portfolioPreviewUrl = URL.createObjectURL(file);
  preview.src = portfolioPreviewUrl;
  preview.classList.remove("hidden");
});

function readImageAsBase64(file) {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      const dataUrl = reader.result;
      const prefix = `data:${file.type};base64,`;
      if (typeof dataUrl !== "string" || !dataUrl.startsWith(prefix)) {
        reject(new Error("画像ファイルを読み込めませんでした。"));
        return;
      }
      resolve(dataUrl.slice(prefix.length));
    };
    reader.onerror = () => reject(new Error("画像ファイルを読み込めませんでした。"));
    reader.readAsDataURL(file);
  });
}

document.querySelector("#portfolioForm").addEventListener("submit", async event => {
  event.preventDefault();
  const form = event.currentTarget;
  const data = new FormData(form);
  const image = data.get("image");
  const error = document.querySelector("#portfolioError");
  error.textContent = "";

  try {
    const imageData = await readImageAsBase64(image);
    await api("/api/portfolio", {
      method:"POST",
      body:JSON.stringify({
        title:data.get("title"),
        summary:data.get("summary"),
        imageData,
        imageContentType:image.type,
        url:data.get("url"),
        tags:data.get("tags"),
        published:data.has("published")
      })
    });
    document.querySelector("#portfolioDialog").close();
    form.reset();
    document.querySelector("#portfolioImagePreview").classList.add("hidden");
    if (portfolioPreviewUrl) URL.revokeObjectURL(portfolioPreviewUrl);
    portfolioPreviewUrl = undefined;
    await loadPortfolio();
  } catch (submitError) {
    error.textContent = submitError.message || "作品を保存できませんでした。";
  }
});

document.querySelector("#projectForm").addEventListener("submit", async event => {
  event.preventDefault();
  const form = new FormData(event.currentTarget);
  const payload = {
    title:form.get("title"), description:form.get("description"), status:form.get("status"),
    budget:Number(form.get("budget") || 0),
    dueDate:form.get("dueDate") ? new Date(form.get("dueDate")).toISOString() : null
  };
  try {
    const method = state.editProjectId ? "PUT" : "POST";
    const path = state.editProjectId ? `/api/projects/${state.editProjectId}` : "/api/projects";
    await api(path,{method,body:JSON.stringify(payload)});
    document.querySelector("#projectDialog").close();
    event.currentTarget.reset();
    state.editProjectId = null;
    await loadAdmin();
  }
  catch (error) { alert("保存に失敗しました"); }
});

document.querySelector("#loginForm").addEventListener("submit", async event => {
  event.preventDefault();
  const form = new FormData(event.currentTarget);
  const response = await fetch("/api/auth/login",{method:"POST",headers:{ "Content-Type":"application/json"},body:JSON.stringify({username:form.get("username"),password:form.get("password")})});
  if (!response.ok) {
    let message = "ユーザー名またはパスワードが違います";
    try {
      const problem = await response.json();
      if (response.status === 403) message = problem.detail || "管理者の承認後にログインできます。";
    } catch {}
    document.querySelector("#loginError").textContent = message;
    return;
  }
  document.querySelector("#loginError").textContent = "";
  document.querySelector("#loginDialog").close();
  await loadSession();
});

document.querySelector("#adminResetPasswordForm").addEventListener("submit", async event => {
  event.preventDefault();
  const form = event.currentTarget;
  const error = document.querySelector("#adminResetPasswordError");
  const password = String(new FormData(form).get("password") || "");
  error.textContent = "";
  document.querySelector("#adminResetPasswordSuccess").classList.add("hidden");
  if (password.length < 6 || hasWildcardPassword(password)) {
    error.textContent = "パスワードは6文字以上で、ワイルドカード（*、?、[、]）は使用できません。";
    return;
  }
  try {
    await api(`/api/admin/users/${form.dataset.userId}/password`, {
      method:"POST",
      body:JSON.stringify({ password })
    });
    document.querySelector("#adminResetPasswordSuccess").textContent =
      "仮パスワードを設定しました。表示して確認し、安全な方法で本人に伝えてください。";
    document.querySelector("#adminResetPasswordSuccess").classList.remove("hidden");
    document.querySelector("#adminResetPasswordSubmit").disabled = true;
  } catch (submitError) {
    error.textContent = submitError.message || "パスワードを変更できませんでした。";
  }
});

document.querySelector("#registerForm").addEventListener("submit", async event => {
  event.preventDefault();
  const form = new FormData(event.currentTarget);
  const error = document.querySelector("#registerError");
  error.textContent = "";
  if (!isValidUsername(String(form.get("username") || ""))) {
    error.textContent = "ユーザー名は3〜32文字の半角英数字、.、_、-で入力してください。";
    return;
  }
  if (form.get("password") !== form.get("confirmPassword")) {
    error.textContent = "確認用パスワードが一致しません。";
    return;
  }
  if (hasWildcardPassword(String(form.get("password") || ""))) {
    error.textContent = "パスワードにワイルドカード（*、?、[、]）は使用できません。";
    return;
  }

  try {
    const response = await fetch("/api/auth/register", {
      method:"POST",
      headers:{ "Content-Type":"application/json" },
      body:JSON.stringify({
        username:form.get("username"),
        email:form.get("email"),
        password:form.get("password"),
        acceptedTerms:form.get("acceptedTerms") === "on",
        acceptedPrivacy:form.get("acceptedPrivacy") === "on"
      })
    });
    if (!response.ok) {
      const body = await response.json();
      error.textContent = body.detail || body.title || "登録申請に失敗しました。";
      return;
    }
    document.querySelector("#registerFields").classList.add("hidden");
    document.querySelector("#registerSuccess").textContent =
      "登録申請を受け付けました。管理者の承認後にログインできます。";
    document.querySelector("#registerSuccess").classList.remove("hidden");
    document.querySelector("#registrationLogin").classList.remove("hidden");
  } catch (submitError) {
    error.textContent = submitError.message || "登録申請に失敗しました。";
  }
});

document.querySelector("#authButton").addEventListener("click", async event => {
  if (state.authenticated) {
    await api("/api/auth/logout",{method:"POST",body:"{}"}); await loadSession();
  } else document.querySelector("#loginDialog").showModal();
});

document.querySelector("#closeAdminResetPassword").addEventListener("click", () =>
  document.querySelector("#adminResetPasswordDialog").close());

document.querySelectorAll(".password-toggle").forEach(button => {
  button.addEventListener("click", () => {
    const input = button.closest(".password-input-wrap").querySelector("input");
    setPasswordVisibility(input, input.type === "password");
  });
});

document.querySelectorAll("dialog").forEach(dialog => dialog.addEventListener("close", () => {
  dialog.querySelectorAll(".password-input-wrap input").forEach(input => setPasswordVisibility(input, false));
}));

document.querySelector("#adminResetPasswordDialog").addEventListener("close", () => {
  const form = document.querySelector("#adminResetPasswordForm");
  form.reset();
  setPasswordVisibility(form.elements.password, false);
  delete form.dataset.userId;
  document.querySelector("#adminResetPasswordError").textContent = "";
  document.querySelector("#adminResetPasswordSuccess").classList.add("hidden");
  document.querySelector("#adminResetPasswordSubmit").disabled = false;
});

document.querySelector("#myPageButton").addEventListener("click", () => {
  if (!state.authenticated) {
    document.querySelector("#loginDialog").showModal();
    return;
  }
  showView("mypage");
});

document.querySelector("#profileIcon").addEventListener("change", event => {
  const file = event.currentTarget.files[0];
  if (!file) return;
  if (file.size > 2 * 1024 * 1024) {
    document.querySelector("#profileError").textContent = "アイコンは2MB以下の画像を選択してください。";
    event.currentTarget.value = "";
    return;
  }
  document.querySelector("#profileIconPreview").src = URL.createObjectURL(file);
});

document.querySelector("#profileForm").addEventListener("submit", async event => {
  event.preventDefault();
  const form = new FormData(event.currentTarget);
  const error = document.querySelector("#profileError");
  error.textContent = "";
  if (!isValidUsername(String(form.get("username") || ""))) {
    error.textContent = "ユーザー名は3〜32文字の半角英数字、.、_、-で入力してください。";
    return;
  }
  const password = String(form.get("password") || "");
  if (password && (password.length < 6 || hasWildcardPassword(password))) {
    error.textContent = "パスワードは6文字以上で、ワイルドカード（*、?、[、]）は使用できません。";
    return;
  }
  try {
    const icon = form.get("icon");
    let iconData = null;
    let iconContentType = null;
    if (icon instanceof File && icon.size > 0) {
      iconData = await readImageAsBase64(icon);
      iconContentType = icon.type;
    }
    const response = await fetch("/api/auth/me", {
      method:"PUT",
      headers:{ "Content-Type":"application/json" },
      body:JSON.stringify({
        username:form.get("username"),
        email:form.get("email"),
        password:form.get("password") || null,
        iconData,
        iconContentType
      })
    });
    if (!response.ok) {
      const body = await response.json();
      error.textContent = body.detail || body.title || "プロフィールを保存できませんでした。";
      return;
    }
    const profile = await response.json();
    state.profile = profile;
    alert("プロフィールを保存しました。");
  } catch (submitError) {
    error.textContent = submitError.message || "プロフィールを保存できませんでした。";
  }
});

loadSession();
