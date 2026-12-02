using System.Net.Http.Json;
using MedicationSystem.Client.Http;
using MedicationSystem.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MedicationSystem.Client.Pages;

public sealed class IndexModel(IApiClient apiClient, LocalStorageManager localStorage, IConfiguration configuration) : PageModel
{
    public int NotificationPollingMilliseconds { get; } = Math.Clamp(configuration.GetValue("Notifications:PollingMilliseconds", 5000), 1000, 60_000);
    [BindProperty] public string Phone { get; set; } = "";
    [BindProperty] public string Password { get; set; } = "";
    [BindProperty] public PatientCreateRequestForm NewPatient { get; set; } = new();
    [BindProperty] public int SelectedPatientId { get; set; }
    [BindProperty] public int SelectedNurseId { get; set; }
    [BindProperty] public int[] SelectedDeviceIds { get; set; } = [];
    [BindProperty] public string LoadingTime { get; set; } = "06:00";
    [BindProperty] public string PlannedTime { get; set; } = "08:00";
    [BindProperty] public int DrugId { get; set; }
    [BindProperty] public decimal Dose { get; set; } = 1;
    [BindProperty] public int DeviceId { get; set; }
    [BindProperty] public int CellId { get; set; }
    [BindProperty] public int TaskId { get; set; }
    [BindProperty] public DateOnly ReportDate { get; set; }
    [BindProperty] public Guid[] EventIds { get; set; } = [];
    [BindProperty] public List<ScheduleUnitForm> ScheduleUnits { get; set; } = [];
    [BindProperty] public List<ConfirmationForm> Confirmations { get; set; } = [];

    public string? Error { get; private set; }
    public string? Notice { get; private set; }
    public string? UserName { get; private set; }
    public string? Role { get; private set; }
    public IReadOnlyList<PatientInfo> Patients { get; private set; } = [];
    public IReadOnlyList<NurseInfo> Nurses { get; private set; } = [];
    public IReadOnlyList<DrugInfo> Drugs { get; private set; } = [];
    public IReadOnlyList<DeviceInfo> Devices { get; private set; } = [];
    public IReadOnlyList<int> AssignableDeviceIds { get; private set; } = [];
    public LoadingInfo? Loading { get; private set; }
    public IReadOnlyList<ScheduleTaskInfo> AvailableIntakes { get; private set; } = [];
    public IReadOnlyList<ArchiveInfo> Statistics { get; private set; } = [];
    public int RegisteredIntakes => Statistics.Count(x => x.PresumedIntake);
    public int MissedRegistrations => Statistics.Count(x => !x.PresumedIntake);
    public int ConfirmedIntakes => Statistics.Count(x => x.Confirmed == true);
    public int UnreviewedIntakes => Statistics.Count(x => x.Confirmed is null);
    public int ReviewedIntakes => Statistics.Count(x => x.Confirmed is not null);
    public string ConfirmationRate => ReviewedIntakes == 0 ? "нет данных" : $"{ConfirmedIntakes * 100.0 / ReviewedIntakes:F1}% проверенных записей";
    public YesterdayIntakes? Yesterday { get; private set; }

    public async Task OnGetAsync(int? patientId = null)
    {
        UserName = localStorage.UserName; Role = localStorage.Role;
        Error = TempData["Error"] as string; Notice = TempData["Notice"] as string;
        if (Role is null) return;
        var client = apiClient;
        Patients = (await (await client.GetAsync("/api/patients")).Content.ReadFromJsonAsync<Response<IReadOnlyList<PatientInfo>>>())?.Data ?? [];
        SelectedPatientId = Role == "Patient" ? (Patients.FirstOrDefault()?.Id ?? 0) : patientId ?? 0;
        var selected = Patients.FirstOrDefault(x => x.Id == SelectedPatientId);
        if (selected is null) return;
        SelectedNurseId = selected.NurseId ?? 0;
        SelectedDeviceIds = selected.DeviceIds;
        Devices = (await (await client.GetAsync($"/api/patients/{SelectedPatientId}/device-states")).Content.ReadFromJsonAsync<Response<IReadOnlyList<DeviceInfo>>>())?.Data ?? [];
        if (Role == "Patient")
        {
            AvailableIntakes = (await (await client.GetAsync("/api/intakes/available")).Content.ReadFromJsonAsync<Response<IReadOnlyList<ScheduleTaskInfo>>>())?.Data ?? [];
        }
        if (Role is "Doctor" or "Nurse")
        {
            var loadingResponse = await client.GetAsync($"/api/patients/{SelectedPatientId}/loading");
            if (loadingResponse.IsSuccessStatusCode) Loading = (await loadingResponse.Content.ReadFromJsonAsync<Response<LoadingInfo>>())?.Data;
            var yesterdayResponse = await client.GetAsync($"/api/patients/{SelectedPatientId}/yesterday");
            if (yesterdayResponse.IsSuccessStatusCode)
            {
                Yesterday = (await yesterdayResponse.Content.ReadFromJsonAsync<Response<YesterdayIntakes>>())?.Data;
                if (Yesterday is not null) ReportDate = Yesterday.Date;
                Confirmations = Yesterday?.Tasks.Select(x => new ConfirmationForm { TaskId = x.Id }).ToList() ?? [];
            }
        }
        if (Role == "Doctor")
        {
            Nurses = (await (await client.GetAsync("/api/nurses")).Content.ReadFromJsonAsync<Response<IReadOnlyList<NurseInfo>>>())?.Data ?? [];
            Drugs = (await (await client.GetAsync("/api/drugs")).Content.ReadFromJsonAsync<Response<IReadOnlyList<DrugInfo>>>())?.Data ?? [];
            AssignableDeviceIds = await client.GetFromJsonAsync<int[]>($"/api/patients/{SelectedPatientId}/assignable-devices") ?? [];
            var schedule = (await (await client.GetAsync($"/api/patients/{SelectedPatientId}/schedule")).Content.ReadFromJsonAsync<Response<ScheduleData>>())?.Data;
            if (schedule is not null)
            {
                LoadingTime = schedule.LoadingTime.ToString("HH:mm");
                var unit = schedule.Units.FirstOrDefault();
                if (unit is not null) { PlannedTime = unit.PlannedTime.ToString("HH:mm"); DrugId = unit.DrugId; Dose = unit.Dose; DeviceId = unit.DeviceId; CellId = unit.CellId; }
                ScheduleUnits = schedule.Units.Select(x => new ScheduleUnitForm { DrugId = x.DrugId, Dose = x.Dose, DeviceId = x.DeviceId, CellId = x.CellId, PlannedTime = x.PlannedTime.ToString("HH:mm") }).ToList();
            }
            if (ScheduleUnits.Count == 0) ScheduleUnits.Add(new ScheduleUnitForm { Dose = 1, PlannedTime = "08:00", DeviceId = Devices.FirstOrDefault()?.Id ?? 0, CellId = Devices.FirstOrDefault()?.Cells.FirstOrDefault()?.Id ?? 0 });
            var stats = await client.GetAsync($"/api/patients/{SelectedPatientId}/statistics");
            if (stats.IsSuccessStatusCode) Statistics = (await stats.Content.ReadFromJsonAsync<Response<IReadOnlyList<ArchiveInfo>>>())?.Data ?? [];
        }
    }
    public async Task<IActionResult> OnGetNotificationsAsync()
    {
        if (!localStorage.IsAuthenticated) return Unauthorized();
        var response = await apiClient.GetAsync("/api/notifications");
        if (!response.IsSuccessStatusCode) return StatusCode((int)response.StatusCode);
        var notes = (await response.Content.ReadFromJsonAsync<Response<IReadOnlyList<NotificationData>>>())?.Data ?? [];
        return new JsonResult(notes);
    }

    public async Task<IActionResult> OnPostLoginAsync()
    {
        var response = await apiClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(Phone, Password));
        if (!response.IsSuccessStatusCode) { Error = "Не удалось войти. Проверьте телефон и пароль."; return Page(); }
        var body = await response.Content.ReadFromJsonAsync<Response<AuthData>>();
        if (body?.Data is null) { Error = "Сервер вернул некорректный ответ."; return Page(); }
        localStorage.StoreAuthentication(body.Data);
        return RedirectToPage();
    }
    public IActionResult OnPostLogout() { localStorage.Clear(); return RedirectToPage(); }
    public async Task<IActionResult> OnPostCreatePatientAsync()
    {
        var res = await apiClient.PostAsJsonAsync("/api/patients", new PatientCreateRequest(NewPatient.Phone, NewPatient.FirstName, NewPatient.LastName, NewPatient.Patronymic, NewPatient.Password));
        TempData[res.IsSuccessStatusCode ? "Notice" : "Error"] = res.IsSuccessStatusCode ? "Пациент зарегистрирован." : "Регистрация не прошла: проверьте телефон и ФИО.";
        return RedirectToPage();
    }
    public async Task<IActionResult> OnPostSetNurseAsync()
    {
        var res = await apiClient.PutAsync($"/api/patients/{SelectedPatientId}/nurse?nurseId={SelectedNurseId}", null);
        return Finish(res, "Медсестра назначена.");
    }
    public async Task<IActionResult> OnPostSetDevicesAsync()
    {
        var res = await apiClient.PutAsJsonAsync($"/api/patients/{SelectedPatientId}/devices", SelectedDeviceIds);
        return Finish(res, "Набор устройств обновлён.");
    }
    public async Task<IActionResult> OnPostSaveScheduleAsync()
    {
        if (!TimeOnly.TryParse(LoadingTime, out var load) || ScheduleUnits.Count == 0) { TempData["Error"] = "Проверьте формат времени и заполните строки расписания."; return Back(); }
        var units = new List<ScheduleUnitData>();
        foreach (var unit in ScheduleUnits.Where(x => x.DrugId > 0))
        {
            if (!TimeOnly.TryParse(unit.PlannedTime, out var planned)) { TempData["Error"] = "Проверьте время каждого приёма."; return Back(); }
            units.Add(new ScheduleUnitData(unit.DrugId, unit.Dose, unit.DeviceId, unit.CellId, planned));
        }
        if (units.Count == 0) { TempData["Error"] = "Добавьте хотя бы один приём."; return Back(); }
        var data = new ScheduleData(load, units);
        return Finish(await apiClient.PutAsJsonAsync($"/api/patients/{SelectedPatientId}/schedule", data), "Расписание сохранено и будет применено при следующей смене рабочего дня.");
    }
    public async Task<IActionResult> OnPostDeleteScheduleAsync() => Finish(await apiClient.DeleteAsync($"/api/patients/{SelectedPatientId}/schedule"), "Шаблон удалён; уже созданные задачи не менялись.");
    public async Task<IActionResult> OnPostUnlockLoadingAsync() => Finish(await apiClient.PostAsJsonAsync($"/api/patients/{SelectedPatientId}/loading/unlock", new UnlockRequest(DeviceId, CellId)), "Команда разблокировки отправлена.");
    public async Task<IActionResult> OnPostCompleteLoadingAsync() => Finish(await apiClient.PostAsync($"/api/patients/{SelectedPatientId}/loading/complete", null), "Команды блокировки отправлены. Загрузка завершится после подтверждения всех устройств; следите за уведомлением.");
    public async Task<IActionResult> OnPostUnlockIntakeAsync() => Finish(await apiClient.PostAsJsonAsync($"/api/intakes/{TaskId}/unlock", new UnlockRequest(DeviceId, CellId)), "Команда разблокировки отправлена.");
    public async Task<IActionResult> OnPostDirectUnlockAsync() => Finish(await apiClient.PostAsJsonAsync($"/api/patients/{SelectedPatientId}/direct-unlock", new UnlockRequest(DeviceId, CellId)), "Команда внепланового доступа отправлена.");
    public async Task<IActionResult> OnPostConfirmYesterdayAsync()
    {
        if (Confirmations.Any(x => x.Taken is null))
        {
            TempData["Error"] = "Выберите подтверждение или отсутствие подтверждения для каждой записи.";
            return Back();
        }
        var payload = new YesterdayReportRequest(ReportDate, Confirmations.Select(x => new IntakeConfirmation(x.TaskId, x.Taken!.Value)).ToList());
        return Finish(await apiClient.PostAsJsonAsync($"/api/patients/{SelectedPatientId}/yesterday/confirm", payload), "Отчёт за вчера сохранён.");
    }
    public async Task<IActionResult> OnPostAckNotificationsAsync() => Finish(await apiClient.PostAsJsonAsync("/api/notifications/ack", EventIds), "Уведомления отмечены прочитанными.");

    private IActionResult Finish(HttpResponseMessage response, string success)
    {
        TempData[response.IsSuccessStatusCode ? "Notice" : "Error"] = response.IsSuccessStatusCode ? success : "Сервер отклонил операцию. Обновите страницу и проверьте состояние.";
        return Back();
    }
    private RedirectToPageResult Back() => RedirectToPage(new { patientId = SelectedPatientId });
}

public sealed class PatientCreateRequestForm { public string Phone { get; set; } = ""; public string FirstName { get; set; } = ""; public string LastName { get; set; } = ""; public string? Patronymic { get; set; } public string Password { get; set; } = ""; }
public sealed class ConfirmationForm { public int TaskId { get; set; } public bool? Taken { get; set; } }
public sealed class ScheduleUnitForm { public int DrugId { get; set; } public decimal Dose { get; set; } = 1; public int DeviceId { get; set; } public int CellId { get; set; } public string PlannedTime { get; set; } = "08:00"; }
