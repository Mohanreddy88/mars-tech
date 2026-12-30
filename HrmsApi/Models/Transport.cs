namespace HrmsApi.Models;

// ── School transport (India): buses, drivers and attendants, routes with their stops, which child uses which stop,
// and the day's trips (who got on and off). The transport FEE stays in the child's fee plan (StudentFeePlan). ──

/// <summary>A school bus or van, with the dates its papers end.</summary>
public class TransportBus
{
    public int       Id              { get; set; }
    public int?      BranchId        { get; set; }
    /// <summary>What everyone calls it: "Bus 3".</summary>
    public string    Name            { get; set; } = string.Empty;
    /// <summary>Registration number, "TS 09 UB 1234".</summary>
    public string    Number          { get; set; } = string.Empty;
    public int       Seats           { get; set; }
    public DateTime? InsuranceUntil  { get; set; }
    public DateTime? FitnessUntil    { get; set; }
    public DateTime? PermitUntil     { get; set; }
    public DateTime? PollutionUntil  { get; set; }
    public string?   Notes           { get; set; }
    public bool      IsActive        { get; set; } = true;
}

/// <summary>A driver or attendant: one of the staff (<see cref="EmployeeId"/>) or a hired bus's own person.</summary>
public class TransportPerson
{
    public const string Driver = "Driver", Attendant = "Attendant";
    public static readonly string[] Roles = { Driver, Attendant };

    public int       Id           { get; set; }
    public int?      BranchId     { get; set; }
    public string    Role         { get; set; } = Driver;
    /// <summary>The staff member; their login opens the route's trips in the app.</summary>
    public int?      EmployeeId   { get; set; }
    public string    Name         { get; set; } = string.Empty;
    public string    Mobile       { get; set; } = string.Empty;
    public string?   LicenceNo    { get; set; }
    public DateTime? LicenceUntil { get; set; }
    public bool      IsActive     { get; set; } = true;

    public Employee? Employee { get; set; }
}

public class TransportRoute
{
    public int     Id          { get; set; }
    public int?    BranchId    { get; set; }
    public string  Name        { get; set; } = string.Empty;
    public int?    BusId       { get; set; }
    public int?    DriverId    { get; set; }
    public int?    AttendantId { get; set; }
    public string? Notes       { get; set; }
    public bool    IsActive    { get; set; } = true;

    public TransportBus?    Bus       { get; set; }
    public TransportPerson? Driver    { get; set; }
    public TransportPerson? Attendant { get; set; }
    public List<TransportStop> Stops  { get; set; } = new();
}

public class TransportStop
{
    public int     Id         { get; set; }
    public int     RouteId    { get; set; }
    public string  Name       { get; set; } = string.Empty;
    /// <summary>"HH:mm": picked up in the morning, dropped in the evening.</summary>
    public string? PickupTime { get; set; }
    public string? DropTime   { get; set; }
    /// <summary>The transport fee slab by name: every year's fee structure has its own slabs, the names stay.</summary>
    public string? SlabName   { get; set; }
    public int     SortOrder  { get; set; }

    public TransportRoute Route { get; set; } = null!;
}

/// <summary>A child's stops. One of them can be empty (one way only), or on another route.</summary>
public class StudentTransport
{
    public int      StudentId     { get; set; }
    public int?     MorningStopId { get; set; }
    public int?     EveningStopId { get; set; }
    public string   UpdatedByName { get; set; } = string.Empty;
    public DateTime UpdatedAt     { get; set; } = DateTime.UtcNow;

    public Student        Student     { get; set; } = null!;
    public TransportStop? MorningStop { get; set; }
    public TransportStop? EveningStop { get; set; }
}

/// <summary>One run of a route: made when the first child is marked.</summary>
public class TransportTrip
{
    public const string Morning = "Morning", Evening = "Evening";
    public static readonly string[] Directions = { Morning, Evening };

    public int       Id          { get; set; }
    public int       RouteId     { get; set; }
    public DateTime  Date        { get; set; }
    public string    Direction   { get; set; } = Morning;
    public DateTime  StartedAt   { get; set; } = DateTime.UtcNow;
    public DateTime? EndedAt     { get; set; }
    public string?   EndedByName { get; set; }

    public TransportRoute Route { get; set; } = null!;
    public List<TransportTripChild> Children { get; set; } = new();
}

public class TransportTripChild
{
    public int       Id        { get; set; }
    public int       TripId    { get; set; }
    public int       StudentId { get; set; }
    public DateTime  OnAt      { get; set; }
    public string    OnByName  { get; set; } = string.Empty;
    public DateTime? OffAt     { get; set; }
    public string?   OffByName { get; set; }

    public TransportTrip Trip    { get; set; } = null!;
    public Student       Student { get; set; } = null!;
}
