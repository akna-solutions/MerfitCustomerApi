using MerfitCustomerApi.Api.Extensions;
using MerfitCustomerApi.Business.Common.Pagination;
using MerfitCustomerApi.Business.Dtos.Customer.Workouts;
using MerfitCustomerApi.Business.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MerfitCustomerApi.Api.Controllers;

/// <summary>
/// MerfitNativeApp Workouts ekraninin antrenman katalogu (listeleme/filtreleme/detay) uc noktalari.
/// Katalog herkese aciktir (misafir modu): giris yapmamis kullanici listeyi ve detayi okuyabilir. Kisisel oneri
/// (personalized=true) yalnizca giris yapmis kullanicinin profiline gore uygulanir; misafirde yok sayilir.
/// </summary>
[ApiController]
[Route("api/workouts")]
[Authorize]
public class WorkoutsController : ControllerBase
{
    /// <summary>Misafir istekleri icin kullanici kimligi; hicbir kullanici kaydiyla eslesmez.</summary>
    private const long AnonymousUserId = 0;

    private readonly IWorkoutService _workoutService;

    public WorkoutsController(IWorkoutService workoutService)
    {
        _workoutService = workoutService;
    }

    /// <summary>
    /// Filtrelenmis, sayfalanmis antrenman listesini dondurur.
    /// Sorgu ornegi: /api/workouts?difficulty=Beginner&amp;duration=under20,20to40&amp;equipment=dumbbells&amp;page=1&amp;pageSize=20
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<ActionResult<PagedResult<CustomerWorkoutListItemDto>>> GetWorkouts(
        [FromQuery] CustomerWorkoutListRequest request,
        CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId is null)
        {
            // Misafir: profil olmadigi icin kisisellestirme uygulanmaz, genel katalog doner.
            request.Personalized = false;
        }

        var result = await _workoutService.GetWorkoutsAsync(userId ?? AnonymousUserId, request, cancellationToken);
        return Ok(result);
    }

    /// <summary>Tek bir antrenmanin, egzersiz listesiyle birlikte detayini dondurur (workout/ActiveWorkout onizlemesi).</summary>
    [HttpGet("{id:long}")]
    [AllowAnonymous]
    public async Task<ActionResult<CustomerWorkoutDetailDto>> GetWorkoutDetail(long id, CancellationToken cancellationToken)
    {
        var result = await _workoutService.GetWorkoutDetailAsync(id, cancellationToken);
        return Ok(result);
    }
}
