using System;
using Game.City;
using Game.Simulation;
using Newtonsoft.Json.Linq;

namespace Chirpy.Data.Topics
{
    public static class EconomyTopics
    {
        public static void Register(CatalogBuilder b, GameData g)
        {
            b.Topic("budget", "the budget",
                    "Income by source (taxes, fees, exports...) and expenses by category (service upkeep, subsidies, imports, loan interest), totals and balance.",
                    "Values are per in-game month, as in the budget panel. Expenses are positive costs.")
                .Keywords("income", "expense", "expenses", "spending", "spend", "profit", "losing", "earning", "balance", "cost", "costs")
                .Metric("totalIncome", "All income", Unit.MoneyPerMonth, () => g.Budget.GetTotalIncome())
                // GetTotalExpenses() is negative; reported as a positive cost like the items.
                .Metric("totalExpenses", "All expenses", Unit.MoneyPerMonth, () => -g.Budget.GetTotalExpenses())
                .Metric("balance", "Income minus expenses", Unit.MoneyPerMonth, () => g.Budget.GetBalance())
                .Metric("income", "Income by source (sources with none are left out)", Unit.MoneyPerMonth, () =>
                {
                    var income = new JObject();
                    for (var i = 0; i < (int)IncomeSource.Count; i++)
                    {
                        var value = g.Budget.GetIncome((IncomeSource)i);
                        if (value != 0) income[((IncomeSource)i).ToString()] = value;
                    }
                    return income;
                })
                .Metric("expenses", "Expenses by category (categories with none are left out)", Unit.MoneyPerMonth, () =>
                {
                    var expenses = new JObject();
                    for (var i = 0; i < (int)ExpenseSource.Count; i++)
                    {
                        var value = g.Budget.GetExpense((ExpenseSource)i);
                        if (value != 0) expenses[((ExpenseSource)i).ToString()] = value;
                    }
                    return expenses;
                });

            b.Topic("taxes", "tax rates",
                    "Tax rates for residential, commercial, industrial and office zones, and tax income.")
                .Keywords("tax", "taxes", "taxation")
                .Metric("residentialTaxRate", "Residential tax rate", Unit.Percent, () => g.Tax.GetTaxRate(TaxAreaType.Residential))
                .Metric("commercialTaxRate", "Commercial tax rate", Unit.Percent, () => g.Tax.GetTaxRate(TaxAreaType.Commercial))
                .Metric("industrialTaxRate", "Industrial tax rate", Unit.Percent, () => g.Tax.GetTaxRate(TaxAreaType.Industrial))
                .Metric("officeTaxRate", "Office tax rate", Unit.Percent, () => g.Tax.GetTaxRate(TaxAreaType.Office))
                .Metric("taxIncome", "Tax income by zone", Unit.MoneyPerMonth, () => new JObject
                {
                    ["residential"] = g.Budget.GetIncome(IncomeSource.TaxResidential),
                    ["commercial"] = g.Budget.GetIncome(IncomeSource.TaxCommercial),
                    ["industrial"] = g.Budget.GetIncome(IncomeSource.TaxIndustrial),
                    ["office"] = g.Budget.GetIncome(IncomeSource.TaxOffice),
                });

            b.Topic("loan", "the loan",
                    "The city's loan: amount owed, interest, daily payment and how much the city could borrow.")
                .Keywords("debt", "owe", "borrow", "borrowed", "interest")
                .Metric("loanAmount", "Amount borrowed", Unit.Money, () => g.Loan.CurrentLoan.m_Amount)
                .Metric("dailyInterestRate", "Daily interest rate", Unit.Percent, () => Math.Round(g.Loan.CurrentLoan.m_DailyInterestRate * 100f, 3))
                .Metric("dailyPayment", "Payment per in-game day", Unit.Money, () => g.Loan.CurrentLoan.m_DailyPayment)
                .Metric("creditLimit", "How much the city can borrow in total", Unit.Money, () => g.Loan.Creditworthiness);
        }
    }
}
