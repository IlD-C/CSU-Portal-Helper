(function (account, password, carrier) {
    "use strict";
    const origin = "https://portal.csu.edu.cn";
    const once = Symbol.for("csu.portal.login.clicked");
    const all = selector => Array.from(document.querySelectorAll(selector));
    const compact = value => (value || "").replace(/\s+/g, "");
    const visible = element => {
        if (!element.getClientRects().length) return false;
        const box = element.getBoundingClientRect();
        if (box.width < 2 || box.height < 2) return false;
        for (let e = element; e; e = e.parentElement) {
            const style = getComputedStyle(e);
            if (style.display === "none" || style.visibility !== "visible" ||
                Number(style.opacity) === 0 || e.hidden || e.inert) return false;
        }
        return true;
    };
    const disabled = e => e.matches(":disabled,[aria-disabled=true]") || e.readOnly;
    const hints = e => ["name", "id", "placeholder", "aria-label", "autocomplete", "alt", "title"]
        .map(attr => e.getAttribute(attr) || "").join(" ");
    // Match explicit user-facing names only. Never infer a provider from a
    // position, an internal option value, or a catch-all such as 校园其他.
    const provider = label => {
        const name = compact(label).normalize("NFKC").replace(/[\u200b-\u200d\u2060\ufeff]/g, "");
        if (/^(?:中国|校园|校园网)?电信(?:宽带|\(宽带\))?$/.test(name)) return "中国电信";
        if (/^(?:中国|校园|校园网)?联通(?:宽带|\(宽带\))?$/.test(name)) return "中国联通";
        if (/^(?:中国|校园|校园网)?移动(?:宽带|\(宽带\))?$/.test(name)) return "中国移动";
        if (/^(?:校园用户|校园网|校园网用户|校园网\(仅校内\)|校园网\(仅校内资源\))$/.test(name)) return "校园网";
        return "";
    };
    const optionName = option => {
        const a = provider(option.label), b = provider(option.text);
        return a && b && a !== b ? "" : a || (!compact(option.label) ? b : "");
    };
    const radioName = input => {
        const aria = provider(input.getAttribute("aria-label"));
        const captions = Array.from(input.labels || []).filter(visible)
            .map(label => compact(label.innerText)).filter(Boolean);
        if (!captions.length) return aria;
        const name = provider(captions[0]);
        return name && (!aria || name === aria) && captions.every(s => provider(s) === name) ? name : "";
    };
    // In the CSU desktop layout the login fields are inside f1, but ISP_select
    // is a direct sibling of f1. The page reads this one select by name.
    function desktopPicker(select, form, user, pass, button) {
        if (!form || select.form !== null || select.hasAttribute("form") ||
            select.getAttribute("name") !== "ISP_select" || form.getAttribute("name") !== "f1" ||
            form.method.toLowerCase() !== "post" || user.getAttribute("name") !== "DDDDD" ||
            pass.getAttribute("name") !== "upass" || button.getAttribute("name") !== "0MKKey") return false;
        const panel = form.parentElement;
        return !!panel && panel === select.parentElement && panel.matches(".edit_loginBox") &&
            panel.querySelectorAll('form[name="f1"]').length === 1;
    }
    function providerControl(form, inputs, text, user, pass, button) {
        const selects = all("select");
        const radios = inputs.filter(e => e.type === "radio");
        // A native select is itself a combobox, even if its role was made explicit.
        const custom = all("[role=combobox],[role=radiogroup]").filter(visible)
            .filter(e => e.tagName !== "SELECT" && !e.querySelector?.("select,input[type=radio]"));
        if (carrier === "无需选择") {
            if (selects.length || radios.length || custom.length ||
                /(?:中国|校园)(?:电信|移动|联通)|选择运营商/.test(text)) return "carrierRequired";
            return {};
        }
        if (!["中国电信", "中国移动", "中国联通", "校园网"].includes(carrier)) return "carrier";
        const choices = [];
        const named = selects.filter(e => e.getAttribute("name") === "ISP_select");
        // With multiple named controls the page might read a different one,
        // including a hidden copy, even if only one appears on screen.
        if (named.length > 1) return "carrierAmbiguous";
        let recognized = false, unusable = false, inScope = false;
        for (const select of selects) {
            if (select.form !== form && !desktopPicker(select, form, user, pass, button)) continue;
            inScope = true;
            if (!visible(select)) continue;
            for (const option of Array.from(select.options)) {
                const name = optionName(option);
                if (!name) continue;
                recognized = true;
                if (name !== carrier) continue;
                if (select.multiple || disabled(select) || disabled(option) || option.hidden ||
                    option.closest("optgroup[hidden],optgroup[disabled]") ||
                    getComputedStyle(option).display === "none") { unusable = true; continue; }
                choices.push({select, option});
            }
        }
        for (const radio of radios) {
            if (radio.form !== form) continue;
            const name = radioName(radio);
            if (!name) continue;
            recognized = true;
            if (name !== carrier) continue;
            if (!radio.name || disabled(radio)) { unusable = true; continue; }
            choices.push({radio});
        }
        if (choices.length > 1) return "carrierAmbiguous";
        if (named.length && choices.length && choices[0].select !== named[0]) return "carrierAmbiguous";
        if (choices.length === 1) return choices[0];
        if (unusable) return "carrierDisabled";
        if (recognized) return "carrierMissing";
        if (custom.length) return "carrierCustom";
        if (selects.length && !inScope) return "carrierOutside";
        if (selects.length && !selects.some(visible)) return "carrierHidden";
        if (named.length && !visible(named[0])) return "carrierHidden";
        if (!selects.length && !radios.length) return "carrierNone";
        return "carrier";
    }
    const local = value => {
        try {
            const url = new URL(value || location.href, document.baseURI);
            return url.origin === origin && url.protocol === "https:" && !url.username && !url.password;
        } catch (_) { return false; }
    };
    function inspect() {
        if (window.top !== window || location.origin !== origin || location.pathname !== "/" ||
            location.username || location.password) return "unexpected";
        if (document[once]) return "blocked";
        if (!document.body || document.readyState === "loading") return "missing";
        const text = compact(document.body.innerText);
        if (/注销|登出|退出登录|已登录|已连接|已在线|登录成功|认证成功|退出认证|下线|log(?:ged)?out|signout/i.test(text))
            return "unexpected";
        if (/验证码|校验码|动态码|动态口令|短信验证|滑块|人机验证|扫码登录|二次验证|双重认证|captcha|one.time.code|verificationcode/i.test(text) ||
            all("input,img,iframe,[role=dialog]").filter(visible)
                .some(e => /captcha|verify.?code|one.time.code|\botp\b|验证码|动态码|校验码/i.test(hints(e))))
            return "challenge";
        if (/失败|错误|异常|锁定|重试|欠费|已过期|已停用|禁止登录|上限|拒绝访问|invalidpassword|incorrectpassword|failed|error/i.test(text))
            return "blocked";
        const inputs = all("input").filter(visible);
        const fields = inputs.filter(e => /^(text|tel|email|number|search|url)$/.test(e.type));
        const passwords = inputs.filter(e => e.type === "password");
        const buttons = all("button,input[type=button],input[type=submit],a,[role=button]")
            .filter(visible).filter(e => {
                const label = compact((e.tagName === "INPUT" ? e.value : e.innerText) ||
                    e.getAttribute("aria-label") || e.getAttribute("title"));
                return /^(登录|登陆|立即登录|立即登陆|上网登录|连接网络|login|signin)$/i.test(label) ||
                    (!label && e.getAttribute("name") === "0MKKey");
            });
        if (fields.length !== 1 || passwords.length !== 1 || buttons.length !== 1) return "missing";
        const user = fields[0], pass = passwords[0], button = buttons[0];
        const labels = Array.from(user.labels || []).map(e => e.innerText).join(" ");
        if (!/账号|帐号|账户|用户名|学号|工号|上网号|(?:^|\s)(?:DDDDD|user(?:[_-]?(?:name|id|account))?|account|login(?:name|id)?|studentid|uid)(?:\s|$)/i.test(hints(user) + " " + labels))
            return "missing";
        if ([user, pass, button].some(disabled) || button.type === "reset") return "blocked";
        if (inputs.some(e => e.type === "checkbox" && !e.checked &&
            (e.required || /协议|同意|条款|agree|terms/i.test(hints(e) + Array.from(e.labels || []).map(l => l.innerText).join("")))))
            return "blocked";
        const form = user.form;
        const owner = e => "form" in e ? e.form : e.closest("form");
        if (pass.form !== form || owner(button) !== form || !local(document.baseURI) ||
            (button.hasAttribute("href") && !/^(?:#|javascript:void\(0\);?)?$/i.test(button.getAttribute("href").trim())))
            return "blocked";
        if ((form && !local(form.getAttribute("action"))) ||
            (button.hasAttribute("formaction") && !local(button.getAttribute("formaction"))) ||
            (!form && (button.hasAttribute("form") || button.hasAttribute("formaction") ||
                user.hasAttribute("form") || pass.hasAttribute("form")))) return "blocked";
        if (form && button.type === "submit") {
            const method = button.getAttribute("formmethod") ?? form.getAttribute("method") ?? "";
            const target = button.getAttribute("formtarget") ?? form.getAttribute("target") ??
                document.querySelector("base[target]")?.getAttribute("target") ?? "";
            if (!/^post$/i.test(method) || (target && !/^_self$/i.test(target))) return "blocked";
        }
        const control = providerControl(form, inputs, text, user, pass, button);
        return typeof control === "string" ? control : {user, pass, button, ...control};
    }
    function emit(element) {
        for (const type of ["input", "change"]) element.dispatchEvent(new Event(type, {bubbles:true}));
    }
    try {
        const fields = inspect();
        if (typeof fields === "string") return fields;
        if (account === "" && password === "") return "ready";
        if (typeof account !== "string" || !account.trim() || typeof password !== "string" || !password)
            return "missing";
        const {user, pass, button, select, option, radio} = fields;
        function recheck() {
            const now = inspect();
            if (typeof now === "string") return now;
            if (now.user !== user || now.pass !== pass || now.button !== button) return "blocked";
            if (now.select !== select || now.option !== option || now.radio !== radio ||
                (select && !option.selected) || (radio && !radio.checked)) return "carrierChanged";
            return "";
        }
        if (select && !option.selected) {
            select.selectedIndex = option.index;
            emit(select);
        }
        if (radio && !radio.checked) {
            radio.checked = true;
            emit(radio);
        }
        let status = recheck();
        if (status) return status;
        const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set;
        set.call(user, account);
        emit(user);
        status = recheck();
        if (status) return status;
        set.call(pass, password);
        emit(pass);
        status = recheck();
        if (status) return status;
        if (!user.validity.valid || !pass.validity.valid || (select && !select.validity.valid) ||
            (radio && !radio.validity.valid)) return "blocked";
        Object.defineProperty(document, once, {value:true});
        HTMLElement.prototype.click.call(button);
        return "clicked";
    } catch (_) { return "blocked"; }
})
