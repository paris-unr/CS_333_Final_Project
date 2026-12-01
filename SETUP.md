# Setting up the new `halo-vision-ci` repository (step by step)

This folder is a **separate copy** of the Halo Vision backend, shared library, and web app plus the
test suites and CI/CD workflows. It has no connection to the team's `Halo_Vision` repository: it has
its own git history and its own GitHub remote. Commands below are for **PowerShell on Windows**.

> Keep this folder **outside** `Halo_Vision\` (it lives at `Downloads\CS_425\halo-vision-ci`).
> A git repo inside another git repo causes confusing nested-repo problems.

---

## 0. Install the tools (once)

| Tool | Check | Get it |
| --- | --- | --- |
| Git | `git --version` | https://git-scm.com/download/win |
| .NET 10 SDK | `dotnet --list-sdks` shows `10.0.x` | https://dotnet.microsoft.com/download/dotnet/10.0 |
| Node.js 22 | `node -v` | https://nodejs.org |
| GitHub account | — | https://github.com |

If you have never used git on this computer, set your identity:

```powershell
git config --global user.name  "Paris Acosta"
git config --global user.email "you@example.com"   # the email on your GitHub account
```

## 1. Open the folder

```powershell
cd $HOME\Downloads\CS_425\halo-vision-ci
```

## 2. Install web dependencies (updates `package-lock.json`)

The coverage tool `@vitest/coverage-v8` was added to `package.json` (pinned to 5.1.0 to match the
installed Vitest). Running `npm install` once adds it to `package-lock.json`, which CI needs
(`npm ci` fails if the two files disagree). Commit the updated `package-lock.json`.

```powershell
cd CompanionApp\Web
npm install
npm run build            # type-check + production build
npm run test:coverage    # 20 tests; prints a coverage table; fails below 75%
cd ..\..
```

## 3. Run the backend tests locally

```powershell
cd CompanionApp\Backend
dotnet test HaloVision.Api.Tests              # 84 unit tests + coverage gate (fails below 75%)
dotnet test HaloVision.Api.IntegrationTests   # 10 integration tests
cd ..\..
```

At the end of the unit-test run you will see a Coverlet table like:

```
+----------------+--------+--------+--------+
| Module         | Line   | Branch | Method |
+----------------+--------+--------+--------+
| HaloVision.Api | xx.xx% | xx.xx% | xx.xx% |
```

Write the real numbers into your report. If anything fails, fix it before step 4. A failing
test here will also fail in GitHub Actions.

## 4. Create the local git repository and first commit

```powershell
git init -b main
git add .
git status          # check: NO bin\, obj\, node_modules\, dist\, *.db, TestResults\ in the list
git commit -m "Initial commit: Halo Vision backend, web app, tests, and CI/CD"
```

## 5. Create the empty repository on GitHub

1. Go to https://github.com/new
2. **Repository name:** `halo-vision-ci`
3. Public or Private (public gets unlimited free Actions minutes; private gets 2,000 free minutes/month).
4. **Do not** tick "Add a README", ".gitignore", or "license" (the repo must be empty).
5. Click **Create repository**.

## 6. Connect and push

Replace `YOUR-GITHUB-USERNAME`:

```powershell
git remote add origin https://github.com/YOUR-GITHUB-USERNAME/halo-vision-ci.git
git push -u origin main
```

A browser window may ask you to sign in to GitHub the first time.

## 7. Watch the first pipeline run

1. On GitHub open the **Actions** tab.
2. The push to `main` starts **Deploy**, which first runs **CI** (unit tests + coverage,
   integration tests, web tests + coverage, package) and then **Deploy** (GitHub Release + Azure if configured).
3. Click into the run: the **Summary** page shows the coverage table; **Artifacts** has the test
   results, HTML coverage report, and the deployable `halovision-app` package.
4. Take screenshots for your report: green jobs, coverage summary, integration-test log, the release.

## 8. Fix the README badges

In `README.md` replace `YOUR-GITHUB-USERNAME`, then:

```powershell
git add README.md
git commit -m "docs: point badges at this repository"
git push
```

## 9. Protect `main` (merge only after tests pass)

GitHub → **Settings → Branches → Add branch ruleset** (or "Add classic branch protection rule"):

* Target branch: `main`
* Require a pull request before merging
* Require status checks to pass → add: `Backend unit tests + coverage (>= 75%)`,
  `Backend integration tests`, `Web app type-check, build, tests + coverage`, `Package deployable app`
  (they appear in the search box after CI has run once on a pull request)

## 10. Demonstrate the commit → test → merge → deploy workflow

```powershell
git switch -c feature/demo-change
# make a small change, e.g. edit README.md
git add .
git commit -m "Demo change"
git push -u origin feature/demo-change
```

1. GitHub shows **Compare & pull request** → open the PR into `main`.
2. CI runs on the PR automatically; the merge button is blocked until it passes.
3. Merge → **Deploy** runs automatically on `main`.

## 11. One-click deployment

GitHub → **Actions → Deploy → Run workflow → Run workflow**. That single click runs every test,
packages the app, creates release `v1.0.N`, and (if configured) deploys to Azure App Service and
checks `/health`. To enable Azure, follow "Enabling the Azure deployment" in `README.md`.

## Optional: show a failing gate (good for the demo/report)

On a branch, add `Assert.True(false);` to any test, push, and open a PR. CI goes red and the PR
cannot merge. Revert afterwards.
