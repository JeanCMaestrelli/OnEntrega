using System.Net;
using System.Net.Http.Json;
using Npgsql;
using OnEntrega.Contracts.V1;

namespace OnEntrega.IntegrationTests;

public sealed partial class OrderAssignmentTests
{
    private string ReplenishmentPath(Guid source) => Root + $"/shifts/{source}/cargo/replenishments";

    [Fact]
    public async Task Vehicle_replenishment_atomically_exchanges_full_and_empty_containers_with_two_immutable_legs_and_idempotent_retry()
    {
        var (source, a, _) = await Driver(); using var ca = a;
        var (destination, b, _) = await Driver(plate:"REP2A23"); using var cb = b;
        var (product, _) = await Catalog(); await Load(source.Id, product.Id);
        (await fixture.OwnerA.PostAsJsonAsync(Root+$"/shifts/{destination.Id}/cargo",new TransferCargoRequest(Guid.NewGuid(),product.Id,"load",0,2,"VAZIOS INICIAIS",0,2))).EnsureSuccessStatusCode();
        var request=new ReplenishCargoRequest(Guid.NewGuid(),destination.Id,product.Id,4,2,"REPOSICAO NA RUA",1,1);
        var replies=await Task.WhenAll(fixture.OwnerA.PostAsJsonAsync(ReplenishmentPath(source.Id),request),fixture.OwnerA.PostAsJsonAsync(ReplenishmentPath(source.Id),request));
        foreach(var reply in replies) Assert.True(reply.IsSuccessStatusCode, await reply.Content.ReadAsStringAsync());
        var from=await Cargo(source.Id); var to=await Cargo(destination.Id);
        Assert.Equal(6,from.Balances.Single().FullQuantity); Assert.Equal(7,from.Balances.Single().EmptyQuantity);
        Assert.Equal(4,to.Balances.Single().FullQuantity); Assert.Equal(0,to.Balances.Single().EmptyQuantity);
        var left=Assert.Single(from.Movements,m=>m.Kind=="transfer"); var right=Assert.Single(to.Movements,m=>m.Kind=="transfer");
        Assert.Equal(-left.FullDelta,right.FullDelta); Assert.Equal(-left.EmptyDelta,right.EmptyDelta);
        var stock=(await fixture.OwnerA.GetFromJsonAsync<StockBalanceResponse>(Root+$"/inventory/balances/{product.Id}?unitId={Unit}"))!;
        Assert.Equal(10,stock.FullQuantity); Assert.Equal(3,stock.EmptyQuantity);
        Assert.Equal(HttpStatusCode.Conflict,(await fixture.OwnerA.PostAsJsonAsync(ReplenishmentPath(source.Id),request with { FullQuantity=3 })).StatusCode);
        await using var connection=new NpgsqlConnection(fixture.RuntimeConnection); await connection.OpenAsync();
        await using(var tx=await connection.BeginTransactionAsync())
        {
            await using var scope=new NpgsqlCommand("SELECT set_config('app.tenant_id',@t,true)",connection,tx);
            scope.Parameters.AddWithValue("t",fixture.CompanyA.Id.ToString()); await scope.ExecuteNonQueryAsync();
            Assert.Equal(0,await new NpgsqlCommand("UPDATE shift_cargo_transfers SET reason='INVALIDO'",connection,tx).ExecuteNonQueryAsync());
            Assert.Equal(1L,await new NpgsqlCommand("SELECT count(*) FROM shift_cargo_transfers",connection,tx).ExecuteScalarAsync());
        }
        await using(var tx=await connection.BeginTransactionAsync())
        {
            await using var scope=new NpgsqlCommand("SELECT set_config('app.tenant_id',@t,true)",connection,tx);
            scope.Parameters.AddWithValue("t",fixture.CompanyB.Id.ToString()); await scope.ExecuteNonQueryAsync();
            Assert.Equal(0L,await new NpgsqlCommand("SELECT count(*) FROM shift_cargo_transfers",connection,tx).ExecuteScalarAsync());
        }
    }

    [Fact]
    public async Task Replenishment_refuses_short_or_reserved_cargo_stale_versions_and_unauthorized_or_cross_branch_operations()
    {
        var (source,a,_)=await Driver(); using var ca=a;
        var (destination,b,_)=await Driver(plate:"REP3A23"); using var cb=b;
        var (product,details)=await Catalog(); await Load(source.Id,product.Id);
        var request=new ReplenishCargoRequest(Guid.NewGuid(),destination.Id,product.Id,11,0,"REPOSICAO",1,0);
        Assert.Equal(HttpStatusCode.Conflict,(await fixture.OwnerA.PostAsJsonAsync(ReplenishmentPath(source.Id),request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await a.PostAsJsonAsync(ReplenishmentPath(source.Id),request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await fixture.OwnerB.PostAsJsonAsync($"/api/v1/tenants/{fixture.CompanyB.Id}/shifts/{source.Id}/cargo/replenishments",request)).StatusCode);
        var otherUnit=await Read<UnitResponse>(await fixture.OwnerA.PostAsJsonAsync(Root+"/units",new CreateUnitRequest("OUTRA FILIAL","RUA TESTE")));
        var (different,c,_)=await Driver(unit:otherUnit.Id,plate:"REP4A23"); using var cc=c;
        Assert.Equal(HttpStatusCode.NotFound,(await fixture.OwnerA.PostAsJsonAsync(ReplenishmentPath(source.Id),request with { ToShiftId=different.Id,FullQuantity=1 })).StatusCode);
        await AssignTrip(await Create(details with { Items=[details.Items[0] with { Quantity=9 }] }),source.Id);
        var reserved=await fixture.OwnerA.PostAsJsonAsync(ReplenishmentPath(source.Id),request with { FullQuantity=2 });
        Assert.Equal(HttpStatusCode.Conflict,reserved.StatusCode); Assert.Contains("cargo_reserved",await reserved.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict,(await fixture.OwnerA.PostAsJsonAsync(ReplenishmentPath(source.Id),request with { FullQuantity=1,ExpectedFromVersion=0 })).StatusCode);
        Assert.Equal(10,(await Cargo(source.Id)).Balances.Single().FullQuantity); Assert.Empty((await Cargo(destination.Id)).Balances);
        Assert.DoesNotContain((await Cargo(source.Id)).Movements,m=>m.Kind=="transfer");
    }
}
